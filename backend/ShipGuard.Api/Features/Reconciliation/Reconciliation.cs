using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Features.Identity;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Reconciliation;

public record Summary(int InvoicesCreated, int Matched, int Discrepancies, int Unmatched);
public record InvoiceView(Guid Id, string Number, string CarrierName, DateOnly InvoiceDate, string Currency, decimal TotalAmount, int LineCount);
public record RecordView(Guid Id, Guid ShipmentId, string ShipmentReference, string Route, string CarrierName, string Currency, Guid? InvoiceId, string? InvoiceNumber,
                         ReconStatus Status, decimal ExpectedAmount, decimal? BilledAmount, decimal Difference, string? Note, DateTime CreatedAt);
public record Counts(int Matched, int Unmatched, int Discrepancy);

/// <summary>
/// Compares DELIVERED shipments with the carrier invoice. The carrier invoices are SIMULATED and deterministic
/// (based on the shipment id) so the demo always shows all three outcomes:
/// about 1 in 11 delivered shipments is missing from the invoice -> UNMATCHED, 1 in 6 is billed 4.50 too high (fuel surcharge) -> DISCREPANCY.
/// </summary>
public class ReconciliationService(ShipGuardDb db, IEventPublisher events, AuditService audit)
{
    public async Task<Summary> RunAsync(Guid tenantId, bool notify)
    {
        var open = await db.Shipments.Where(s => s.TenantId == tenantId && s.Status == ShipmentStatus.DELIVERED
            && !db.Reconciliation.Any(r => r.ShipmentId == s.Id)).ToListAsync();

        int invoices = 0, matched = 0, disc = 0, unmatched = 0;
        foreach (var g in open.GroupBy(s => (s.CarrierId, s.Currency, Day: DateOnly.FromDateTime(s.UpdatedAt))))
        {
            var invoice = new CarrierInvoice
            {
                TenantId = tenantId, CarrierId = g.Key.CarrierId, Currency = g.Key.Currency, InvoiceDate = g.Key.Day.AddDays(1),
                Number = "INV-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
            };
            decimal total = 0; int lines = 0;
            foreach (var s in g)
            {
                var h = Hashing.Stable(s.Id);
                var rec = new ReconciliationRecord { TenantId = tenantId, ShipmentId = s.Id, ExpectedAmount = s.QuotedPrice };
                if (h % 11 == 0)
                {
                    rec.Status = ReconStatus.UNMATCHED; rec.Difference = s.QuotedPrice; rec.Note = "Delivered but not found on the carrier invoice (simulated)";
                    unmatched++;
                }
                else
                {
                    var surcharge = h % 6 == 0;
                    var billed = surcharge ? s.QuotedPrice + 4.50m : s.QuotedPrice;
                    db.InvoiceLines.Add(new InvoiceLine { InvoiceId = invoice.Id, ShipmentId = s.Id, Amount = billed });
                    rec.InvoiceId = invoice.Id; rec.BilledAmount = billed; rec.Difference = billed - s.QuotedPrice;
                    rec.Status = surcharge ? ReconStatus.DISCREPANCY : ReconStatus.MATCHED;
                    rec.Note = surcharge ? "Carrier billed 4.50 above the quoted price (fuel surcharge)" : null;
                    total += billed; lines++;
                    if (surcharge) disc++; else matched++;
                }
                db.Reconciliation.Add(rec);
            }
            if (lines > 0) { invoice.TotalAmount = total; invoice.LineCount = lines; db.CarrierInvoices.Add(invoice); invoices++; }
        }
        await db.SaveChangesAsync();
        if (notify)
        {
            if (invoices > 0) await events.PublishAsync(new("SETTLEMENT_MATCHED", tenantId, null, null, $"{invoices} invoice(s) reconciled: {matched} matched"));
            if (disc + unmatched > 0) await events.PublishAsync(new("RECONCILIATION_DISCREPANCY", tenantId, null, null, $"{disc} discrepancies and {unmatched} unmatched shipments need attention"));
            await audit.LogAsync("RECONCILIATION_RUN", "TENANT", tenantId, $"{invoices} invoices, {matched} matched, {disc} discrepancies, {unmatched} unmatched");
        }
        return new Summary(invoices, matched, disc, unmatched);
    }

    /// <summary>Runs every night at 02:00 for every tenant (registered in Program.cs).</summary>
    public async Task RunAllAsync() { foreach (var id in await db.Orgs.Select(o => o.Id).ToListAsync()) await RunAsync(id, false); }
}

public class NightlyReconciliation(IServiceScopeFactory scopes, ILogger<NightlyReconciliation> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            var next = now.Date.AddHours(2); if (next <= now) next = next.AddDays(1);
            try { await Task.Delay(next - now, ct); } catch (TaskCanceledException) { return; }
            try { using var scope = scopes.CreateScope(); await scope.ServiceProvider.GetRequiredService<ReconciliationService>().RunAllAsync(); }
            catch (Exception e) { log.LogError(e, "Nightly reconciliation failed"); }
        }
    }
}

[ApiController, Authorize, Route("api")]
public class ReconciliationController(ShipGuardDb db, ICurrentUser me, ReconciliationService service) : ControllerBase
{
    [HttpGet("carrier-invoices")]
    public async Task<PagedResult<InvoiceView>> Invoices(int page = 0, int size = 8)
    {
        var carriers = await db.Carriers.Where(c => c.TenantId == me.TenantId).ToDictionaryAsync(c => c.Id, c => c.Name);
        var paged = await db.CarrierInvoices.Where(i => i.TenantId == me.TenantId).OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.CreatedAt).ToPagedAsync(page, size);
        return new PagedResult<InvoiceView>(paged.Items.Select(i => new InvoiceView(i.Id, i.Number, carriers.GetValueOrDefault(i.CarrierId, "-"), i.InvoiceDate, i.Currency, i.TotalAmount, i.LineCount)).ToList(),
            paged.Page, paged.Size, paged.Total, paged.TotalPages);
    }

    [HttpGet("reconciliation")]
    public async Task<PagedResult<RecordView>> List(int page = 0, int size = 10, ReconStatus? status = null)
    {
        var q = db.Reconciliation.Where(r => r.TenantId == me.TenantId);
        if (status is { } st) q = q.Where(r => r.Status == st);
        var paged = await q.OrderByDescending(r => r.CreatedAt).ToPagedAsync(page, size);
        return new PagedResult<RecordView>(await Map(paged.Items), paged.Page, paged.Size, paged.Total, paged.TotalPages);
    }

    [HttpGet("reconciliation/{id:guid}")]
    public async Task<RecordView> Get(Guid id)
    {
        var r = await db.Reconciliation.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == me.TenantId) ?? throw AppException.NotFound("Record not found");
        return (await Map([r]))[0];
    }

    [HttpGet("reconciliation/counts")]
    public async Task<Counts> CountsAsync()
    {
        var by = await db.Reconciliation.Where(r => r.TenantId == me.TenantId).GroupBy(r => r.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        int N(ReconStatus s) => by.FirstOrDefault(x => x.Key == s)?.N ?? 0;
        return new Counts(N(ReconStatus.MATCHED), N(ReconStatus.UNMATCHED), N(ReconStatus.DISCREPANCY));
    }

    [HttpPost("reconciliation/run"), Authorize(Policy = Policies.Book)]
    public Task<Summary> Run() => service.RunAsync(me.TenantId, true);

    private async Task<List<RecordView>> Map(List<ReconciliationRecord> items)
    {
        var sIds = items.Select(r => r.ShipmentId).ToList();
        var ships = await db.Shipments.Where(s => sIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        var iIds = items.Where(r => r.InvoiceId != null).Select(r => r.InvoiceId!.Value).ToList();
        var invs = await db.CarrierInvoices.Where(i => iIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number);
        var carriers = await db.Carriers.Where(c => c.TenantId == me.TenantId).ToDictionaryAsync(c => c.Id, c => c.Name);
        return items.Select(r =>
        {
            var s = ships.GetValueOrDefault(r.ShipmentId);
            return new RecordView(r.Id, r.ShipmentId, s?.Reference ?? "-", s is null ? "-" : $"{s.OriginCity} → {s.DestinationCity}",
                s is null ? "-" : carriers.GetValueOrDefault(s.CarrierId, "-"), s?.Currency ?? "EUR", r.InvoiceId,
                r.InvoiceId is { } iid ? invs.GetValueOrDefault(iid) : null, r.Status, r.ExpectedAmount, r.BilledAmount, r.Difference, r.Note, r.CreatedAt);
        }).ToList();
    }
}
