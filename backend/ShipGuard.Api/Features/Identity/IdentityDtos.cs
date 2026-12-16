using System.ComponentModel.DataAnnotations;
using ShipGuard.Api.Domain;

namespace ShipGuard.Api.Features.Identity;

public static class PasswordRules
{
    public const string Pattern = @"^(?=.*[A-Za-z])(?=.*\d).{8,72}$";
    public const string Message = "Password must be 8+ characters with at least one letter and one number";
}

public record RegisterTenantRequest(
    [Required, StringLength(120)] string OrganizationName,
    [Required, StringLength(120)] string FullName,
    [Required, EmailAddress, StringLength(160)] string Email,
    [Required, RegularExpression(PasswordRules.Pattern, ErrorMessage = PasswordRules.Message)] string Password);

public record LoginRequest([Required] string Email, [Required] string Password);
public record RefreshRequest([Required] string RefreshToken);

public record UserProfile(Guid Id, string Email, string FullName, Role Role, Guid TenantId, string TenantShortId,
                          string TenantName, EnvironmentType Environment, DateTime? LastLoginAt);

public record AuthResponse(string AccessToken, string RefreshToken, int ExpiresInSeconds, UserProfile User);

public record TenantView(Guid Id, string ShortId, string Name, EnvironmentType Environment, string? WebhookUrl, DateTime CreatedAt, int UserCount);

public record TeamMember(Guid Id, string Email, string FullName, Role Role, bool Active, DateTime CreatedAt, DateTime? LastLoginAt);

public record CreateUserRequest(
    [Required, StringLength(120)] string FullName,
    [Required, EmailAddress, StringLength(160)] string Email,
    [Required, RegularExpression(PasswordRules.Pattern, ErrorMessage = PasswordRules.Message)] string Password,
    [Required] Role Role);

public record UpdateUserRequest(Role? Role, bool? Active);

public record WebhookSettingsRequest([StringLength(300), RegularExpression("^$|^https?://.+", ErrorMessage = "Must be an http(s) URL")] string? WebhookUrl);

public record CreateApiKeyRequest([Required, StringLength(80)] string Name);
public record ApiKeyView(Guid Id, string Name, string Prefix, bool Revoked, DateTime CreatedAt);
public record ApiKeyCreated(ApiKeyView Key, string Secret);

public record AuditView(Guid Id, string Action, string? ActorEmail, string? ActorRole, string? EntityType, string? EntityId,
                        string? Details, string? Ip, string? CorrelationId, DateTime CreatedAt);
