using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using ShipGuard.Api.Common;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Infrastructure;

namespace ShipGuard.Api.Features.Identity;

public class AuthService(ShipGuardDb db, JwtService jwt, AuditService audit)
{
    /// <summary>Creates a tenant (SANDBOX), its first user (SHIPPER_ADMIN) and three demo carriers.</summary>
    public async Task<AuthResponse> RegisterTenantAsync(RegisterTenantRequest r)
    {
        var email = r.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email)) throw AppException.Conflict("An account with this email already exists");

        var org = new ShipperOrg { Name = r.OrganizationName.Trim() };
        var user = new AppUser
        {
            TenantId = org.Id, Email = email, FullName = r.FullName.Trim(), Role = Role.SHIPPER_ADMIN,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(r.Password), LastLoginAt = DateTime.UtcNow,
        };
        db.Orgs.Add(org);
        db.Users.Add(user);
        db.Carriers.AddRange(DefaultCarriers(org.Id));
        await db.SaveChangesAsync();
        await audit.RecordAsync(org.Id, user.Id, user.Email, user.Role.ToString(), "TENANT_REGISTERED", "TENANT", org.Id, $"Organization '{org.Name}' created in SANDBOX");
        return await IssueAsync(user, org);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest r)
    {
        var email = r.Email.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user is null || !user.Active || !BCrypt.Net.BCrypt.Verify(r.Password, user.PasswordHash))
        {
            await audit.RecordAsync(user?.TenantId, user?.Id, email, "ANONYMOUS", "LOGIN_FAILED", "USER", user?.Id, "Invalid credentials");
            throw AppException.Unauthorized("Invalid email or password");
        }
        user.LastLoginAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        var org = await db.Orgs.FirstAsync(o => o.Id == user.TenantId);
        await audit.RecordAsync(org.Id, user.Id, user.Email, user.Role.ToString(), "LOGIN", "USER", user.Id, "Signed in");
        return await IssueAsync(user, org);
    }

    /// <summary>Rotating refresh: the old token is revoked and a new pair is issued.</summary>
    public async Task<AuthResponse> RefreshAsync(string raw)
    {
        var hash = Hashing.Sha256Hex(raw);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash);
        if (token is null || token.Revoked || token.ExpiresAt < DateTime.UtcNow) throw AppException.Unauthorized("Session expired, please sign in again");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == token.UserId && u.Active) ?? throw AppException.Unauthorized("Account disabled");
        token.Revoked = true;
        await db.SaveChangesAsync();
        var org = await db.Orgs.FirstAsync(o => o.Id == user.TenantId);
        return await IssueAsync(user, org);
    }

    public async Task LogoutAsync(string raw)
    {
        var hash = Hashing.Sha256Hex(raw);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash);
        if (token is null) return;
        token.Revoked = true;
        await db.SaveChangesAsync();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == token.UserId);
        if (user != null) await audit.RecordAsync(user.TenantId, user.Id, user.Email, user.Role.ToString(), "LOGOUT", "USER", user.Id, "Signed out");
    }

    public static UserProfile Profile(AppUser u, ShipperOrg o) =>
        new(u.Id, u.Email, u.FullName, u.Role, o.Id, o.ShortId, o.Name, o.Environment, u.LastLoginAt);

    public static List<Carrier> DefaultCarriers(Guid tenantId) =>
    [
        new() { TenantId = tenantId, Name = "Atlas Freight", Code = "ATLAS", ReliabilityScore = 0.95, RatePerKm = 0.52m, WebhookSecret = NewSecret() },
        new() { TenantId = tenantId, Name = "BlueRoute Express", Code = "BLUEROUTE", ReliabilityScore = 0.88, RatePerKm = 0.61m, WebhookSecret = NewSecret() },
        new() { TenantId = tenantId, Name = "Sahara Cargo", Code = "SAHARA", ReliabilityScore = 0.72, RatePerKm = 0.38m, WebhookSecret = NewSecret() },
    ];

    public static string NewSecret() => "whsec_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    private async Task<AuthResponse> IssueAsync(AppUser u, ShipperOrg org)
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        db.RefreshTokens.Add(new RefreshToken { UserId = u.Id, TokenHash = Hashing.Sha256Hex(raw), ExpiresAt = DateTime.UtcNow.AddDays(jwt.RefreshDays) });
        await db.SaveChangesAsync();
        return new AuthResponse(jwt.CreateAccessToken(u), raw, jwt.AccessSeconds, Profile(u, org));
    }
}
