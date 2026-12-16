using Microsoft.EntityFrameworkCore;
using Prometheus;
using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Features.Identity;
using ShipGuard.Api.Features.Risk;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Shipments;

/// <summary>Shipment lifecycle: create (idempotent) -> risk check -> book / review / hold -> tracking -> delivered.</summary>
public class ShipmentService(ShipGuardDb db, ICurrentUser me, RiskScoringService risk, RedisGuard redis,
                             IEventPublisher events, AuditService audit, IHttpContextAccessor http)
{
    private static readonly Counter Created = Metrics.CreateCounter("shipguard_shipments_created_total", "Shipments created", "status");

    // webhook event type -> (new status, statuses it is allowed from)
    private static readonly Dictionary<string, (ShipmentStatus To, ShipmentStatus[] From)> Tracking = new()
    {
        ["picked_up"] = (ShipmentStatus.PICKED_UP, new[] { ShipmentStatus.BOOKED }),
        ["in_transit"] = (ShipmentStatus.IN_TRANSIT, new[] { ShipmentStatus.PICKED_UP, ShipmentStatus.DELAYED }),
        ["delayed"] = (ShipmentStatus.DELAYED, new[] { ShipmentStatus.PICKED_UP, ShipmentStatus.IN_TRANSIT }),
        ["delivered"] = (ShipmentStatus.DELIVERED, new[] { ShipmentStatus.IN_TRANSIT, ShipmentStatus.DELAYED }),
        ["returned"] = (ShipmentStatus.RETURNED, new[] { ShipmentStatus.IN_TRANSIT, ShipmentStatus.DELAYED }),
    };
    public static readonly string[] TrackingTypes = Tracking.Keys.ToArray();

    // ------------------------------------------------------------------ create
    public async Task<CreateResult> CreateAsync(CreateShipmentRequest r, string? idemKey)
    {
        if (string.IsNullOrWhiteSpace(idemKey) || idemKey.Length > 80) throw AppException.BadRequest("Idempotency-Key must be 1-80 characters");
        var hash = Hashing.Sha256Hex($"{r.OriginCity}|{r.DestinationCity}|{r.WeightKg}|{r.LengthCm}|{r.WidthCm}|{r.HeightCm}|{r.DeclaredValue}|{r.Currency}|{r.ServiceLevel}|{r.CarrierId}");

        var existing = await db.IdempotencyRecords.FirstOrDefaultAsync(x => x.TenantId == me.TenantId && x.Key == idemKey);
        if (existing is not null) return await Replay(existing, hash);

        var lockKey = $"idem:{me.TenantId}:{idemKey}";
        var acquired = await redis.SetIfAbsentAsync(lockKey, TimeSpan.FromHours(24)); // null = Redis down: the DB unique index protects us
        if (acquired == false)
        {
            existing = await db.IdempotencyRecords.FirstOrDefaultAsync(x => x.TenantId == me.TenantId && x.Key == idemKey);
            if (existing is not null) return await Replay(existing, hash);
            throw AppException.Conflict("A request with this Idempotency-Key is still being processed");
        }
        try { return new CreateResult(await DoCreate(r, idemKey, hash), false); }
        catch { await redis.DeleteAsync(lockKey); throw; }
    }

    private async Task<ShipmentView> DoCreate(CreateShipmentRequest r, string idemKey, string hash)
    {
        var origin = Geo.Find(r.OriginCity) ?? throw AppException.BadRequest($"Unknown origin city '{r.OriginCity}'");
        var dest = Geo.Find(r.DestinationCity) ?? throw AppException.BadRequest($"Unknown destination city '{r.DestinationCity}'");
        if (origin.Name == dest.Name) throw AppException.BadRequest("Origin and destination must be different");

        var carriers = await db.Carriers.Where(c => c.TenantId == me.TenantId && c.Active).ToListAsync();
        var carrier = r.CarrierId is { } cid
            ? carriers.FirstOrDefault(c => c.Id == cid) ?? throw AppException.BadRequest("Unknown or inactive carrier")
            : carriers.OrderByDescending(c => c.ReliabilityScore).FirstOrDefault() ?? throw AppException.BadRequest("No active carrier"); // rules-based: most reliable
        var org = await db.Orgs.FirstAsync(o => o.Id == me.TenantId);

        var now = DateTime.UtcNow;
        var distance = Geo.DistanceKm(origin, dest);
        var s = new Shipment
        {
            TenantId = me.TenantId, CarrierId = carrier.Id, Reference = NewReference(), OriginCity = origin.Name, DestinationCity = dest.Name,
            DistanceKm = distance, WeightKg = r.WeightKg, LengthCm = r.LengthCm, WidthCm = r.WidthCm, HeightCm = r.HeightCm,
            DeclaredValue = r.DeclaredValue, Currency = r.Currency, ServiceLevel = r.ServiceLevel, QuotedPrice = Quote(distance, r.WeightKg, r.ServiceLevel, carrier),
            ExpectedDelivery = ExpectedDelivery(now, distance, r.ServiceLevel), CreatedById = me.UserId, CreatedByName = me.Name,
            IdempotencyKey = idemKey, CorrelationId = Correlation(), Environment = org.Environment, CreatedAt = now, UpdatedAt = now,
        };

        await using var tx = await db.Database.BeginTransactionAsync();
        db.Shipments.Add(s);
        AddEvent(s, "CREATED", $"Shipment request received: {s.OriginCity} -> {s.DestinationCity}", null, me.Name);
        db.IdempotencyRecords.Add(new IdempotencyRecord { TenantId = me.TenantId, Key = idemKey, RequestHash = hash, ShipmentId = s.Id });
        await db.SaveChangesAsync(); // the UNIQUE(tenant, key) index fails here when a concurrent duplicate exists

        // Synchronous risk check BEFORE the shipment is routed to the carrier.
        var a = await risk.AssessAsync(s, carrier, now);
        AddEvent(s, "RISK_SCORED", $"Risk score {a.Score:0.00} -> {a.Band} (model {a.ModelVersion})", null, "risk-engine");

        var pending = new List<DomainEvent>();
        switch (a.Band)
        {
            case RiskBand.AUTO_ROUTE:
                Book(s, "risk-engine");
                pending.Add(new("SHIPMENT_BOOKED", s.TenantId, s.Id, s.Reference, $"Booked with {carrier.Name}, tracking {s.TrackingNumber}"));
                break;
            case RiskBand.REVIEW:
                AddEvent(s, "REVIEW_REQUIRED", "Sent to the risk review queue", null, "risk-engine");
                pending.Add(new("RISK_REVIEW_REQUIRED", s.TenantId, s.Id, s.Reference, $"Risk score {a.Score:0.00}"));
                break;
            default:
                s.Status = ShipmentStatus.HELD;
                s.HoldReason = $"Held by the risk engine (score {a.Score:0.00})";
                AddEvent(s, "HELD", s.HoldReason, null, "risk-engine");
                pending.Add(new("SHIPMENT_HELD", s.TenantId, s.Id, s.Reference, s.HoldReason));
                break;
        }
        s.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        Created.WithLabels(s.Status.ToString()).Inc();
        await audit.LogAsync("SHIPMENT_CREATED", "SHIPMENT", s.Id, $"{s.Reference} {s.OriginCity}->{s.DestinationCity} {s.WeightKg}kg -> {s.Status}");
        foreach (var e in pending) await events.PublishAsync(e);
        return await ViewAsync(s, true);
    }

    private async Task<CreateResult> Replay(IdempotencyRecord rec, string hash)
    {
        if (rec.RequestHash != hash) throw AppException.Unprocessable("This Idempotency-Key was already used with a different request");
        var s = await db.Shipments.FirstAsync(x => x.Id == rec.ShipmentId);
        return new CreateResult(await ViewAsync(s, true), true);
    }

    // ------------------------------------------------------------------ transitions
    /// <summary>Routes the shipment to its carrier: assigns a tracking number and sets BOOKED. The caller saves.</summary>
    public void Book(Shipment s, string actor)
    {
        s.TrackingNumber ??= "SG" + Random.Shared.NextInt64(100_000_000, 999_999_999);
        s.Status = ShipmentStatus.BOOKED;
        s.HoldReason = null;
        s.UpdatedAt = DateTime.UtcNow;
        AddEvent(s, "BOOKED", $"Booked with the carrier, tracking {s.TrackingNumber}", null, actor);
    }

    public void Hold(Shipment s, string reason, string actor)
    {
        s.Status = ShipmentStatus.HELD;
        s.HoldReason = reason;
        s.UpdatedAt = DateTime.UtcNow;
        AddEvent(s, "HELD", reason, null, actor);
    }

    public async Task<ShipmentView> CancelAsync(Guid id)
    {
        var s = await Owned(id);
        if (s.Status is not (ShipmentStatus.CREATED or ShipmentStatus.BOOKED or ShipmentStatus.HELD))
            throw AppException.Conflict("Only shipments that have not been picked up can be cancelled");
        s.Status = ShipmentStatus.CANCELLED;
        s.UpdatedAt = DateTime.UtcNow;
        AddEvent(s, "CANCELLED", $"Cancelled by {me.Name}", null, me.Name);
        await db.SaveChangesAsync();
        await audit.LogAsync("SHIPMENT_CANCELLED", "SHIPMENT", s.Id, s.Reference);
        return await ViewAsync(s, true);
    }

    /// <summary>Applies a carrier tracking event if the transition is allowed. Returns false when ignored. The caller saves.</summary>
    public bool ApplyTracking(Shipment s, string type, string? location, string actor)
    {
        if (!Tracking.TryGetValue(type, out var rule) || !rule.From.Contains(s.Status)) return false;
        s.Status = rule.To;
        s.UpdatedAt = DateTime.UtcNow;
        AddEvent(s, type.ToUpperInvariant(), $"Carrier reported: {type.Replace('_', ' ')}", location, actor);
        return true;
    }

    public async Task PublishTrackingEvent(Shipment s)
    {
        if (s.Status == ShipmentStatus.DELAYED) await events.PublishAsync(new("SHIPMENT_DELAYED", s.TenantId, s.Id, s.Reference, $"Delayed on the way to {s.DestinationCity}"));
        else if (s.Status == ShipmentStatus.DELIVERED) await events.PublishAsync(new("SHIPMENT_DELIVERED", s.TenantId, s.Id, s.Reference, $"Delivered in {s.DestinationCity}"));
    }

    // ------------------------------------------------------------------ queries
    public async Task<PagedResult<ShipmentView>> SearchAsync(int page, int size, ShipmentStatus? status, RiskBand? band, string? q)
    {
        var query = db.Shipments.Where(s => s.TenantId == me.TenantId);
        if (status is { } st) query = query.Where(s => s.Status == st);
        if (band is { } b) query = query.Where(s => s.RiskBand == b);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var like = $"%{q.Trim()}%";
            query = query.Where(s => EF.Functions.ILike(s.Reference, like) || EF.Functions.ILike(s.OriginCity, like)
                || EF.Functions.ILike(s.DestinationCity, like) || (s.TrackingNumber != null && EF.Functions.ILike(s.TrackingNumber, like)));
        }
        var paged = await query.OrderByDescending(s => s.CreatedAt).ToPagedAsync(page, size);
        var org = await db.Orgs.FirstAsync(o => o.Id == me.TenantId);
        var carriers = await db.Carriers.Where(c => c.TenantId == me.TenantId).ToDictionaryAsync(c => c.Id, c => c.Name);
        return new PagedResult<ShipmentView>(paged.Items.Select(s => Map(s, org, carriers.GetValueOrDefault(s.CarrierId, "-"), null)).ToList(),
            paged.Page, paged.Size, paged.Total, paged.TotalPages);
    }

    public async Task<ShipmentView> GetAsync(Guid id) => await ViewAsync(await Owned(id), true);

    public async Task<Shipment> Owned(Guid id) =>
        await db.Shipments.FirstOrDefaultAsync(s => s.Id == id && s.TenantId == me.TenantId) ?? throw AppException.NotFound("Shipment not found");

    public async Task<ShipmentView> ViewAsync(Shipment s, bool withEvents)
    {
        var org = await db.Orgs.FirstAsync(o => o.Id == s.TenantId);
        var carrier = await db.Carriers.Where(c => c.Id == s.CarrierId).Select(c => c.Name).FirstOrDefaultAsync() ?? "-";
        List<EventView>? evs = null;
        if (withEvents)
            evs = await db.ShipmentEvents.Where(e => e.ShipmentId == s.Id).OrderBy(e => e.CreatedAt)
                .Select(e => new EventView(e.Type, e.Message, e.Location, e.Actor, e.CreatedAt)).ToListAsync();
        return Map(s, org, carrier, evs);
    }

    private static ShipmentView Map(Shipment s, ShipperOrg o, string carrier, List<EventView>? evs) =>
        new(s.Id, s.Reference, o.Id, o.Name, o.ShortId, s.CarrierId, carrier, s.TrackingNumber, s.OriginCity, s.DestinationCity, s.DistanceKm,
            s.WeightKg, s.LengthCm, s.WidthCm, s.HeightCm, s.DeclaredValue, s.Currency, s.ServiceLevel, s.Status, s.QuotedPrice, s.RiskScore,
            s.RiskBand, s.RiskAssessmentId, s.HoldReason, s.CreatedByName, s.ReviewedByName, s.IdempotencyKey, s.CorrelationId, s.Environment,
            s.ExpectedDelivery, s.CreatedAt, s.UpdatedAt, evs);

    // ------------------------------------------------------------------ helpers
    public void AddEvent(Shipment s, string type, string? message, string? location, string? actor, DateTime? at = null) =>
        db.ShipmentEvents.Add(new ShipmentEvent { ShipmentId = s.Id, Type = type, Message = message, Location = location, Actor = actor, CreatedAt = at ?? DateTime.UtcNow });

    public static string NewReference() => "SHP-" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5));

    public static decimal Quote(double distanceKm, double weightKg, ServiceLevel level, Carrier c)
    {
        var mult = level switch { ServiceLevel.ECONOMY => 0.85m, ServiceLevel.EXPRESS => 1.6m, _ => 1m };
        return Math.Round((12m + (decimal)distanceKm * c.RatePerKm * mult + (decimal)weightKg * 0.45m), 2);
    }

    public static DateTime ExpectedDelivery(DateTime from, double distanceKm, ServiceLevel level)
    {
        var perDay = level switch { ServiceLevel.ECONOMY => 350.0, ServiceLevel.EXPRESS => 900.0, _ => 550.0 };
        return from.AddDays(Math.Ceiling(distanceKm / perDay) + 1);
    }

    private string? Correlation() => http.HttpContext?.Items[CorrelationIdMiddleware.Header]?.ToString();
}
