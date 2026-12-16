using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Notifications;

/// <summary>Turns domain events into in-app notifications for the right roles. E-mail is SIMULATED (a log line).</summary>
public class NotificationService(ShipGuardDb db, ILogger<NotificationService> log)
{
    private static readonly Role[] Ops = [Role.SHIPPER_ADMIN, Role.SHIPPER_OPERATOR, Role.PLATFORM_ADMIN];
    private static readonly Role[] Risk = [Role.RISK_REVIEWER, Role.SHIPPER_ADMIN, Role.PLATFORM_ADMIN];
    private static readonly Role[] RiskAndOps = [Role.RISK_REVIEWER, Role.SHIPPER_ADMIN, Role.SHIPPER_OPERATOR, Role.PLATFORM_ADMIN];

    public async Task HandleAsync(DomainEvent e)
    {
        var (roles, title, sev, link) = e.Type switch
        {
            "SHIPMENT_BOOKED" => (Ops, "Shipment booked", Severity.INFO, "/shipments"),
            "SHIPMENT_DELIVERED" => (Ops, "Shipment delivered", Severity.INFO, "/shipments"),
            "SHIPMENT_DELAYED" => (RiskAndOps, "Shipment delayed", Severity.WARNING, "/shipments"),
            "RISK_REVIEW_REQUIRED" => (Risk, "Shipment needs risk review", Severity.WARNING, "/risk"),
            "SHIPMENT_HELD" => (RiskAndOps, "Alert: shipment on hold", Severity.CRITICAL, "/shipments"),
            "SETTLEMENT_MATCHED" => (Ops, "Invoices reconciled", Severity.INFO, "/reconciliation"),
            "RECONCILIATION_DISCREPANCY" => (Ops, "Reconciliation discrepancy", Severity.WARNING, "/reconciliation"),
            _ => (Array.Empty<Role>(), "", Severity.INFO, ""),
        };
        if (roles.Length == 0) return;
        var users = await db.Users.Where(u => u.TenantId == e.TenantId && u.Active && roles.Contains(u.Role)).ToListAsync();
        foreach (var u in users)
        {
            db.Notifications.Add(Make(u.TenantId, u.Id, e.Type, e.Reference is null ? title : $"{title} · {e.Reference}", e.Message, sev, link));
            log.LogInformation("[EMAIL simulated] to={Email} subject=\"{Title}\"", u.Email, title);
        }
        await db.SaveChangesAsync();
    }

    public static Notification Make(Guid tenantId, Guid userId, string type, string title, string? message, Severity sev, string link) => new()
    {
        TenantId = tenantId, UserId = userId, Type = type, Title = title.Length > 140 ? title[..140] : title,
        Message = message is { Length: > 400 } ? message[..400] : message, Severity = sev, Link = link, EmailStatus = "SENT_SIMULATED",
    };
}

public record NotificationView(Guid Id, string Type, string Title, string? Message, Severity Severity, bool Read, string? EmailStatus, string? Link, DateTime CreatedAt);

[ApiController, Authorize, Route("api/notifications")]
public class NotificationsController(ShipGuardDb db, ICurrentUser me) : ControllerBase
{
    [HttpGet]
    public async Task<PagedResult<NotificationView>> List(int page = 0, int size = 20, bool unreadOnly = false)
    {
        var q = db.Notifications.Where(n => n.UserId == me.UserId);
        if (unreadOnly) q = q.Where(n => !n.Read);
        return await q.OrderByDescending(n => n.CreatedAt)
            .Select(n => new NotificationView(n.Id, n.Type, n.Title, n.Message, n.Severity, n.Read, n.EmailStatus, n.Link, n.CreatedAt))
            .ToPagedAsync(page, Math.Min(size, 50));
    }

    [HttpGet("unread-count")]
    public async Task<object> Unread() => new { count = await db.Notifications.CountAsync(n => n.UserId == me.UserId && !n.Read) };

    [HttpPost("{id:guid}/read")]
    public async Task<NotificationView> Read(Guid id)
    {
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me.UserId) ?? throw AppException.NotFound("Notification not found");
        n.Read = true;
        await db.SaveChangesAsync();
        return new NotificationView(n.Id, n.Type, n.Title, n.Message, n.Severity, n.Read, n.EmailStatus, n.Link, n.CreatedAt);
    }

    [HttpPost("read-all")]
    public async Task<object> ReadAll() => new { updated = await db.Notifications.Where(n => n.UserId == me.UserId && !n.Read).ExecuteUpdateAsync(s => s.SetProperty(n => n.Read, true)) };
}
