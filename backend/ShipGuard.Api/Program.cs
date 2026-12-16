using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Prometheus;
using Serilog;
using Serilog.Formatting.Compact;
using ShipGuard.Api.Common;
using ShipGuard.Api.Features.Demo;
using ShipGuard.Api.Features.Identity;
using ShipGuard.Api.Features.Notifications;
using ShipGuard.Api.Features.Reconciliation;
using ShipGuard.Api.Features.Risk;
using ShipGuard.Api.Features.Shipments;
using ShipGuard.Api.Infrastructure;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// ---- logging: Serilog. LOG_JSON=true -> structured JSON lines; otherwise readable text with the correlation id ----
builder.Host.UseSerilog((ctx, cfg) =>
{
    cfg.ReadFrom.Configuration(ctx.Configuration).Enrich.FromLogContext();
    if (ctx.Configuration.GetValue<bool>("LOG_JSON")) cfg.WriteTo.Console(new CompactJsonFormatter());
    else cfg.WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] [{CorrelationId}] {Message:lj}{NewLine}{Exception}");
});

var config = builder.Configuration;

// ---- database (PostgreSQL) ----
// DB_HOST/DB_PORT/DB_NAME/DB_USER/DB_PASSWORD (used by Render) override the connection string when present.
var connectionString = config["DB_HOST"] is { Length: > 0 } host
    ? $"Host={host};Port={config["DB_PORT"] ?? "5432"};Database={config["DB_NAME"]};Username={config["DB_USER"]};Password={config["DB_PASSWORD"]};SSL Mode=Prefer;Trust Server Certificate=true"
    : config.GetConnectionString("Default");
builder.Services.AddDbContext<ShipGuardDb>(o => o.UseNpgsql(connectionString));

// ---- Redis: never blocks startup, never throws to callers (see RedisGuard) ----
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
{
    var opts = ConfigurationOptions.Parse(RedisConnection(config["Redis:ConnectionString"]));
    opts.AbortOnConnectFail = false;
    opts.ConnectTimeout = 300;
    opts.SyncTimeout = 300;
    opts.AsyncTimeout = 300;
    return ConnectionMultiplexer.Connect(opts);
});
builder.Services.AddSingleton<RedisGuard>();

// ---- auth ----
builder.Services.Configure<JwtOptions>(config.GetSection("Jwt"));
builder.Services.AddSingleton<JwtService>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    var jwt = config.GetSection("Jwt").Get<JwtOptions>()!;
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = jwt.Issuer, ValidateAudience = false, ValidateLifetime = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Secret)), ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "name", RoleClaimType = "role",
    };
});
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy(Policies.Admin, p => p.RequireRole("SHIPPER_ADMIN", "PLATFORM_ADMIN"));
    o.AddPolicy(Policies.Book, p => p.RequireRole("SHIPPER_ADMIN", "SHIPPER_OPERATOR", "PLATFORM_ADMIN"));
    o.AddPolicy(Policies.Review, p => p.RequireRole("RISK_REVIEWER", "SHIPPER_ADMIN", "PLATFORM_ADMIN"));
    o.AddPolicy(Policies.ReadAudit, p => p.RequireRole("SHIPPER_ADMIN", "PLATFORM_ADMIN", "SUPPORT"));
    o.AddPolicy(Policies.PlatformAdmin, p => p.RequireRole("PLATFORM_ADMIN"));
});

// ---- application services ----
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddSingleton<RiskModel>();
builder.Services.AddScoped<RiskScoringService>();
builder.Services.AddScoped<RiskReviewService>();
builder.Services.AddScoped<ShipmentService>();
builder.Services.AddScoped<WebhookService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<IEventPublisher, InProcessEventPublisher>();
builder.Services.AddScoped<ReconciliationService>();
builder.Services.AddScoped<DemoDataService>();
builder.Services.AddHostedService<DemoSeeder>();            // creates tables + demo data (must be registered first)
builder.Services.AddHostedService<NightlyReconciliation>();

builder.Services.AddHealthChecks().AddCheck<DbHealthCheck>("database", tags: ["ready"]);

builder.Services.AddControllers().AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins((config["Cors:Origins"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    .WithHeaders("Authorization", "Content-Type", "Idempotency-Key", "X-Correlation-Id").WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
    .WithExposedHeaders("X-Correlation-Id", "Idempotent-Replay", "X-RateLimit-Limit")));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "ShipGuard API", Version = "v1", Description = "Shipments, risk scoring, reconciliation and identity. Click Authorize and paste an access token from /api/auth/login." });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT" });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement { [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = [] });
});

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<ProblemDetailsMiddleware>();
app.UseMiddleware<RateLimitMiddleware>();
app.UseCors();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseHttpMetrics();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new() { Predicate = c => c.Tags.Contains("ready") });
app.MapMetrics("/metrics").RequireAuthorization(Policies.PlatformAdmin);
app.UseSwagger();
app.UseSwaggerUI();
app.MapFallbackToFile("index.html"); // the Angular app (hash routing, so no other server rules are needed)

app.Run();

public partial class Program
{
    /// <summary>Accepts both "host:port" and URLs like redis://:password@host:6379 (what hosting platforms give you).</summary>
    public static string RedisConnection(string? raw)
    {
        raw ??= "localhost:6379";
        if (!raw.StartsWith("redis://") && !raw.StartsWith("rediss://")) return raw;
        var u = new Uri(raw);
        var password = u.UserInfo.Contains(':') ? u.UserInfo.Split(':', 2)[1] : u.UserInfo;
        return $"{u.Host}:{(u.Port > 0 ? u.Port : 6379)}" + (password.Length > 0 ? $",password={password}" : "") + (u.Scheme == "rediss" ? ",ssl=true" : "");
    }
} // lets the tests start the app with WebApplicationFactory
