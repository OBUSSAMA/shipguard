using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Prometheus;
using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Shipments;

/// <summary>
/// Carrier tracking webhooks: 1) verify the HMAC signature with the carrier's secret, 2) drop duplicates
/// (Redis SET NX + database record), 3) apply the status change.
/// </summary>
public class WebhookService(ShipGuardDb db, RedisGuard redis, ShipmentService shipments)
{
    private static readonly Counter WebhookCounter = Metrics.CreateCounter("shipguard_webhooks_total", "Carrier webhooks", "result");

    public string Sign(Carrier carrier, string payload) => WebhookSignature.Header(carrier.WebhookSecret, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), payload);

    /// <summary>Returns PROCESSED, DUPLICATE or IGNORED. Throws 400 on a bad signature, 404 on an unknown carrier.</summary>
    public async Task<string> HandleAsync(Guid carrierId, string payload, string? signature)
    {
        var carrier = await db.Carriers.FirstOrDefaultAsync(c => c.Id == carrierId) ?? throw AppException.NotFound("Unknown carrier");
        if (!WebhookSignature.Verify(carrier.WebhookSecret, signature, payload, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 300))
        {
            WebhookCounter.WithLabels("bad_signature").Inc();
            throw AppException.BadRequest("Invalid webhook signature");
        }

        string eventId, type, tracking; string? location;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            eventId = root.GetProperty("id").GetString() ?? "";
            type = root.GetProperty("type").GetString() ?? "";
            tracking = root.GetProperty("trackingNumber").GetString() ?? "";
            location = root.TryGetProperty("location", out var loc) ? loc.GetString() : null;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { throw AppException.BadRequest("Malformed event"); }
        if (eventId == "" || type == "" || tracking == "") throw AppException.BadRequest("Malformed event");

        var dedupKey = $"{carrierId}:{eventId}";
        if (await redis.SetIfAbsentAsync($"webhook:{dedupKey}", TimeSpan.FromHours(24)) == false || await db.WebhookEvents.AnyAsync(w => w.EventId == dedupKey))
        {
            WebhookCounter.WithLabels("duplicate").Inc();
            return "DUPLICATE";
        }

        db.WebhookEvents.Add(new WebhookEventRecord { EventId = dedupKey, CarrierId = carrierId, Type = type });
        var s = await db.Shipments.FirstOrDefaultAsync(x => x.TenantId == carrier.TenantId && x.CarrierId == carrierId && x.TrackingNumber == tracking);
        var applied = s is not null && shipments.ApplyTracking(s, type, location, carrier.Name);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        {
            WebhookCounter.WithLabels("duplicate").Inc(); // lost a race with the same event: it was processed once
            return "DUPLICATE";
        }
        if (!applied) { WebhookCounter.WithLabels("ignored").Inc(); return "IGNORED"; }
        WebhookCounter.WithLabels("processed").Inc();
        await shipments.PublishTrackingEvent(s!);
        return "PROCESSED";
    }
}
