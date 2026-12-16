using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Features.Identity;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Dashboard;

public record DayPoint(string Date, int Created, int Delayed);
public record Slice(string Name, int Count);
public record DashboardSummary(int TotalShipments, int ActiveShipments, double AutoRoutedRate, double ReviewRate, double HeldRate, int PendingReviews,
                               int Matched, int Unmatched, int Discrepancies, List<DayPoint> ShipmentsOverTime, List<Slice> Decisions,
                               List<Slice> RiskBands, List<Slice> Statuses, List<AuditView> RecentActivity);

/// <summary>Dashboard numbers. Computed in memory from the last 30 days: fine for a demo; a real system would use SQL aggregates or a read model.</summary>
[ApiController, Authorize, Route("api/dashboard")]
public class DashboardController(ShipGuardDb db, ICurrentUser me) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<DashboardSummary> Summary()
    {
        var t = me.TenantId;
        var since = DateTime.UtcNow.AddDays(-30);
        var ships = await db.Shipments.Where(s => s.TenantId == t && s.CreatedAt >= since).Select(s => new { s.Status, s.CreatedAt, s.RiskScore, s.UpdatedAt }).ToListAsync();
        var total = await db.Shipments.CountAsync(s => s.TenantId == t);
        var assess = await db.RiskAssessments.Where(a => a.TenantId == t).Select(a => new { a.Band, a.Score, a.ReviewStatus }).ToListAsync();

        double n = Math.Max(assess.Count, 1);
        double Rate(RiskBand b) => assess.Count(a => a.Band == b) / n;

        var today = DateTime.UtcNow.Date;
        var series = Enumerable.Range(0, 14).Select(i => today.AddDays(i - 13)).Select(d => new DayPoint(
            d.ToString("yyyy-MM-dd"),
            ships.Count(s => s.CreatedAt.Date == d),
            ships.Count(s => s.Status == ShipmentStatus.DELAYED && s.UpdatedAt.Date == d))).ToList();

        string[] labels = ["0.0-0.2", "0.2-0.4", "0.4-0.6", "0.6-0.8", "0.8-1.0"];
        var buckets = new int[5];
        foreach (var a in assess) buckets[Math.Min(4, (int)(a.Score * 5))]++;

        var by = await db.Reconciliation.Where(r => r.TenantId == t).GroupBy(r => r.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
        int Rc(ReconStatus s) => by.FirstOrDefault(x => x.Key == s)?.N ?? 0;

        var activity = await db.AuditLogs.Where(a => a.TenantId == t).OrderByDescending(a => a.CreatedAt).Take(8)
            .Select(a => new AuditView(a.Id, a.Action, a.ActorEmail, a.ActorRole, a.EntityType, a.EntityId, a.Details, a.Ip, a.CorrelationId, a.CreatedAt)).ToListAsync();

        var active = ships.Count(s => s.Status is ShipmentStatus.BOOKED or ShipmentStatus.PICKED_UP or ShipmentStatus.IN_TRANSIT or ShipmentStatus.DELAYED);
        return new DashboardSummary(total, active, Rate(RiskBand.AUTO_ROUTE), Rate(RiskBand.REVIEW), Rate(RiskBand.HOLD),
            assess.Count(a => a.ReviewStatus == ReviewStatus.PENDING), Rc(ReconStatus.MATCHED), Rc(ReconStatus.UNMATCHED), Rc(ReconStatus.DISCREPANCY), series,
            Enum.GetValues<RiskBand>().Select(b => new Slice(b.ToString(), assess.Count(a => a.Band == b))).ToList(),
            labels.Select((l, i) => new Slice(l, buckets[i])).ToList(),
            Enum.GetValues<ShipmentStatus>().Select(s => new Slice(s.ToString(), ships.Count(x => x.Status == s))).Where(s => s.Count > 0).ToList(), activity);
    }
}
