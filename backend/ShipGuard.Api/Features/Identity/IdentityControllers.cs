using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Identity;

[ApiController, Route("api/auth")]
public class AuthController(AuthService auth) : ControllerBase
{
    [HttpPost("register-tenant")]
    public async Task<ActionResult<AuthResponse>> RegisterTenant(RegisterTenantRequest r)
        => StatusCode(201, await auth.RegisterTenantAsync(r));

    [HttpPost("login")]
    public async Task<AuthResponse> Login(LoginRequest r) => await auth.LoginAsync(r);

    [HttpPost("refresh")]
    public async Task<AuthResponse> Refresh(RefreshRequest r) => await auth.RefreshAsync(r.RefreshToken);

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(RefreshRequest r) { await auth.LogoutAsync(r.RefreshToken); return NoContent(); }
}

/// <summary>Profile, tenant settings, team (RBAC), API keys, carriers and the audit trail.</summary>
[ApiController, Authorize, Route("api")]
public class AccountController(ShipGuardDb db, ICurrentUser me, AuditService audit) : ControllerBase
{
    [HttpGet("users/me")]
    public async Task<UserProfile> Me()
    {
        var u = await db.Users.FirstAsync(x => x.Id == me.UserId);
        return AuthService.Profile(u, await Org());
    }

    [HttpGet("tenants/me")]
    public async Task<TenantView> Tenant()
    {
        var o = await Org();
        return new TenantView(o.Id, o.ShortId, o.Name, o.Environment, o.WebhookUrl, o.CreatedAt, await db.Users.CountAsync(u => u.TenantId == o.Id));
    }

    [HttpPut("tenants/me/webhook"), Authorize(Policy = Policies.Admin)]
    public async Task<TenantView> SetWebhook(WebhookSettingsRequest r)
    {
        var o = await Org();
        o.WebhookUrl = string.IsNullOrWhiteSpace(r.WebhookUrl) ? null : r.WebhookUrl;
        await db.SaveChangesAsync();
        await audit.LogAsync("WEBHOOK_URL_UPDATED", "TENANT", o.Id, $"Webhook endpoint set to {o.WebhookUrl}");
        return await Tenant();
    }

    // ---------- team ----------
    [HttpGet("users"), Authorize(Policy = Policies.ReadAudit)]
    public async Task<List<TeamMember>> Team() =>
        await db.Users.Where(u => u.TenantId == me.TenantId).OrderBy(u => u.CreatedAt)
            .Select(u => new TeamMember(u.Id, u.Email, u.FullName, u.Role, u.Active, u.CreatedAt, u.LastLoginAt)).ToListAsync();

    [HttpPost("auth/register"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<TeamMember>> CreateUser(CreateUserRequest r)
    {
        GuardRole(r.Role);
        var email = r.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email)) throw AppException.Conflict("A user with this email already exists");
        var u = new AppUser { TenantId = me.TenantId, Email = email, FullName = r.FullName.Trim(), Role = r.Role, PasswordHash = BCrypt.Net.BCrypt.HashPassword(r.Password) };
        db.Users.Add(u);
        await db.SaveChangesAsync();
        await audit.LogAsync("USER_CREATED", "USER", u.Id, $"Created {u.Email} as {u.Role}");
        return StatusCode(201, new TeamMember(u.Id, u.Email, u.FullName, u.Role, u.Active, u.CreatedAt, u.LastLoginAt));
    }

    [HttpPatch("users/{id:guid}"), Authorize(Policy = Policies.Admin)]
    public async Task<TeamMember> UpdateUser(Guid id, UpdateUserRequest r)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == me.TenantId) ?? throw AppException.NotFound("User not found");
        if (u.Id == me.UserId) throw AppException.BadRequest("You cannot change your own role or status");
        if (r.Role is { } role) { GuardRole(role); u.Role = role; }
        if (r.Active is { } active) u.Active = active;
        await db.SaveChangesAsync();
        await audit.LogAsync("USER_UPDATED", "USER", u.Id, $"{u.Email} -> role {u.Role}, active={u.Active}");
        return new TeamMember(u.Id, u.Email, u.FullName, u.Role, u.Active, u.CreatedAt, u.LastLoginAt);
    }

    // ---------- API keys ----------
    [HttpGet("api-keys"), Authorize(Policy = Policies.Admin)]
    public async Task<List<ApiKeyView>> Keys() =>
        await db.ApiKeys.Where(k => k.TenantId == me.TenantId).OrderByDescending(k => k.CreatedAt)
            .Select(k => new ApiKeyView(k.Id, k.Name, k.Prefix, k.Revoked, k.CreatedAt)).ToListAsync();

    [HttpPost("api-keys"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<ApiKeyCreated>> CreateKey(CreateApiKeyRequest r)
    {
        var secret = "sg_test_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var k = new ApiKey { TenantId = me.TenantId, Name = r.Name.Trim(), Prefix = secret[..12], KeyHash = Hashing.Sha256Hex(secret), CreatedBy = me.UserId };
        db.ApiKeys.Add(k);
        await db.SaveChangesAsync();
        await audit.LogAsync("API_KEY_CREATED", "API_KEY", k.Id, $"Key '{k.Name}' ({k.Prefix}...)");
        return StatusCode(201, new ApiKeyCreated(new ApiKeyView(k.Id, k.Name, k.Prefix, k.Revoked, k.CreatedAt), secret));
    }

    [HttpDelete("api-keys/{id:guid}"), Authorize(Policy = Policies.Admin)]
    public async Task<ApiKeyView> RevokeKey(Guid id)
    {
        var k = await db.ApiKeys.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == me.TenantId) ?? throw AppException.NotFound("API key not found");
        k.Revoked = true;
        await db.SaveChangesAsync();
        await audit.LogAsync("API_KEY_REVOKED", "API_KEY", k.Id, $"Key '{k.Name}' revoked");
        return new ApiKeyView(k.Id, k.Name, k.Prefix, k.Revoked, k.CreatedAt);
    }

    // ---------- audit ----------
    [HttpGet("audit-logs"), Authorize(Policy = Policies.ReadAudit)]
    public async Task<PagedResult<AuditView>> AuditLogs(int page = 0, int size = 20, string? q = null)
    {
        var query = db.AuditLogs.Where(a => a.TenantId == me.TenantId);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var like = $"%{q.Trim()}%";
            query = query.Where(a => EF.Functions.ILike(a.ActorEmail!, like) || EF.Functions.ILike(a.Details!, like) || EF.Functions.ILike(a.Action, like));
        }
        return await query.OrderByDescending(a => a.CreatedAt)
            .Select(a => new AuditView(a.Id, a.Action, a.ActorEmail, a.ActorRole, a.EntityType, a.EntityId, a.Details, a.Ip, a.CorrelationId, a.CreatedAt))
            .ToPagedAsync(page, size);
    }

    private Task<ShipperOrg> Org() => db.Orgs.FirstAsync(o => o.Id == me.TenantId);

    /// <summary>Only a PLATFORM_ADMIN may hand out the PLATFORM_ADMIN role.</summary>
    private void GuardRole(Role target)
    {
        if (target == Role.PLATFORM_ADMIN && me.Role != Role.PLATFORM_ADMIN) throw AppException.Forbidden("Only a platform admin can assign the PLATFORM_ADMIN role");
    }
}
