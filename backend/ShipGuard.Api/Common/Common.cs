using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ShipGuard.Api.Domain;

namespace ShipGuard.Api.Common;

/// <summary>A business error with the HTTP status to return (turned into ProblemDetails).</summary>
public class AppException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
    public static AppException NotFound(string m) => new(404, m);
    public static AppException BadRequest(string m) => new(400, m);
    public static AppException Conflict(string m) => new(409, m);
    public static AppException Unauthorized(string m) => new(401, m);
    public static AppException Forbidden(string m) => new(403, m);
    public static AppException Unprocessable(string m) => new(422, m);
}

public record PagedResult<T>(List<T> Items, int Page, int Size, int Total, int TotalPages);

public static class QueryExtensions
{
    public static async Task<PagedResult<T>> ToPagedAsync<T>(this IQueryable<T> q, int page, int size)
    {
        page = Math.Max(page, 0);
        size = Math.Clamp(size, 1, 100);
        var total = await q.CountAsync();
        var items = await q.Skip(page * size).Take(size).ToListAsync();
        return new PagedResult<T>(items, page, size, total, (int)Math.Ceiling(total / (double)size));
    }
}

public static class Hashing
{
    public static string Sha256Hex(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    /// <summary>A number that is always the same for the same id (unlike Guid.GetHashCode across runs).</summary>
    public static int Stable(Guid id) => Math.Abs(BitConverter.ToInt32(id.ToByteArray(), 0) & 0x7fffffff);
}

/// <summary>Who is calling: read from the verified JWT.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid UserId { get; }
    Guid TenantId { get; }
    Role Role { get; }
    string Email { get; }
    string Name { get; }
}

public class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? P => accessor.HttpContext?.User;
    public bool IsAuthenticated => P?.Identity?.IsAuthenticated == true;
    private string C(string t) => P?.FindFirst(t)?.Value ?? throw AppException.Unauthorized("Not authenticated");
    public Guid UserId => Guid.Parse(C("sub"));
    public Guid TenantId => Guid.Parse(C("org"));
    public Role Role => Enum.Parse<Role>(C("role"));
    public string Email => C("email");
    public string Name => C("name");
}

public static class Policies
{
    public const string Admin = "Admin";            // manage team, keys, settings
    public const string Book = "Book";              // create / cancel shipments
    public const string Review = "Review";          // decide risk review cases
    public const string ReadAudit = "ReadAudit";
    public const string PlatformAdmin = "PlatformAdmin";
}
