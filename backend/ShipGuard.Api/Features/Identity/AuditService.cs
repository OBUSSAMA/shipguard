using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Identity;

/// <summary>Writes the audit trail: who did what, when, from where. Append-only.</summary>
public class AuditService(ShipGuardDb db, ICurrentUser me, IHttpContextAccessor http)
{
    /// <summary>Logs an action by the signed-in user (or by "system" when nobody is signed in).</summary>
    public Task LogAsync(string action, string? entityType, object? entityId, string? details)
        => me.IsAuthenticated
            ? RecordAsync(me.TenantId, me.UserId, me.Email, me.Role.ToString(), action, entityType, entityId, details)
            : RecordAsync(null, null, "system", "SYSTEM", action, entityType, entityId, details);

    public async Task RecordAsync(Guid? tenantId, Guid? actorId, string? email, string? role, string action, string? entityType, object? entityId, string? details)
    {
        var ctx = http.HttpContext;
        var ip = ctx?.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',')[0].Trim() ?? ctx?.Connection.RemoteIpAddress?.ToString();
        db.AuditLogs.Add(new AuditLog
        {
            TenantId = tenantId, ActorId = actorId, ActorEmail = email, ActorRole = role, Action = action,
            EntityType = entityType, EntityId = entityId?.ToString(),
            Details = details is { Length: > 500 } ? details[..500] : details,
            Ip = ip, CorrelationId = ctx?.Items[CorrelationIdMiddleware.Header]?.ToString(),
        });
        await db.SaveChangesAsync();
    }
}
