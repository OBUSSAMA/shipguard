using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ShipGuard.Api.Domain;

namespace ShipGuard.Api.Infrastructure;

public class JwtOptions
{
    public string Secret { get; set; } = "";
    public string Issuer { get; set; } = "shipguard";
    public int AccessMinutes { get; set; } = 15;
    public int RefreshDays { get; set; } = 7;
}

/// <summary>Short-lived access tokens (HS256) carrying user, tenant and role.</summary>
public class JwtService(IOptions<JwtOptions> options)
{
    private readonly JwtOptions _o = options.Value;
    public int AccessSeconds => _o.AccessMinutes * 60;
    public int RefreshDays => _o.RefreshDays;

    public string CreateAccessToken(AppUser u)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_o.Secret));
        var claims = new[]
        {
            new Claim("sub", u.Id.ToString()),
            new Claim("org", u.TenantId.ToString()),
            new Claim("role", u.Role.ToString()),
            new Claim("email", u.Email),
            new Claim("name", u.FullName),
        };
        var token = new JwtSecurityToken(_o.Issuer, null, claims, expires: DateTime.UtcNow.AddMinutes(_o.AccessMinutes),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
