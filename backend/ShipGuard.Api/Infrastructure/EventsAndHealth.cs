using Microsoft.Extensions.Diagnostics.HealthChecks;
using ShipGuard.Api.Features.Notifications;

namespace ShipGuard.Api.Infrastructure;

/// <summary>Raised inside the app when something important happens. The notification module reacts to it.
/// Publishing the same events to Kafka (with an outbox) is the planned next step: only IEventPublisher changes.</summary>
public record DomainEvent(string Type, Guid TenantId, Guid? ShipmentId, string? Reference, string Message);

public interface IEventPublisher { Task PublishAsync(DomainEvent e); }

public class InProcessEventPublisher(NotificationService notifications, ILogger<InProcessEventPublisher> log) : IEventPublisher
{
    public async Task PublishAsync(DomainEvent e)
    {
        try { await notifications.HandleAsync(e); }
        catch (Exception ex) { log.LogWarning(ex, "Could not handle event {Type}", e.Type); } // never break the main flow
    }
}

public class DbHealthCheck(ShipGuardDb db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
        => await db.Database.CanConnectAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Database unreachable");
}

/// <summary>Stripe-style webhook signature: header "t=&lt;unix seconds&gt;,v1=&lt;hex HMAC-SHA256 of 't.payload'&gt;".
/// Verified in constant time; old timestamps are rejected to stop replays.</summary>
public static class WebhookSignature
{
    public static string Header(string secret, long timestamp, string payload) => $"t={timestamp},v1={Hmac(secret, $"{timestamp}.{payload}")}";

    public static bool Verify(string secret, string? header, string payload, long nowSeconds, long toleranceSeconds)
    {
        if (string.IsNullOrEmpty(header)) return false;
        long? t = null; string? v1 = null;
        foreach (var part in header.Split(','))
        {
            var kv = part.Trim().Split('=', 2);
            if (kv.Length != 2) continue;
            if (kv[0] == "t" && long.TryParse(kv[1], out var parsed)) t = parsed;
            if (kv[0] == "v1") v1 = kv[1];
        }
        if (t is null || v1 is null || Math.Abs(nowSeconds - t.Value) > toleranceSeconds) return false;
        var expected = System.Text.Encoding.UTF8.GetBytes(Hmac(secret, $"{t}.{payload}"));
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(expected, System.Text.Encoding.UTF8.GetBytes(v1));
    }

    private static string Hmac(string secret, string data)
    {
        using var h = new System.Security.Cryptography.HMACSHA256(System.Text.Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(data))).ToLowerInvariant();
    }
}
