using System.Net;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Serilog.Context;
using ShipGuard.Api.Common;

namespace ShipGuard.Api.Infrastructure;

/// <summary>Gives every request a correlation id (X-Correlation-Id or generated) and puts it in every log line.</summary>
public class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string Header = "X-Correlation-Id";

    public async Task Invoke(HttpContext ctx)
    {
        var id = ctx.Request.Headers[Header].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(id) || id.Length > 64) id = Guid.NewGuid().ToString();
        ctx.Items[Header] = id;
        ctx.Response.Headers[Header] = id;
        using (LogContext.PushProperty("CorrelationId", id)) await next(ctx);
    }
}

public class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task Invoke(HttpContext ctx)
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        return next(ctx);
    }
}

/// <summary>Same error format everywhere (RFC 7807 ProblemDetails), never leaking stack traces.</summary>
public class ProblemDetailsMiddleware(RequestDelegate next, ILogger<ProblemDetailsMiddleware> log)
{
    public async Task Invoke(HttpContext ctx)
    {
        try { await next(ctx); }
        catch (AppException e) { await Write(ctx, e.Status, e.Message); }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        {
            await Write(ctx, 409, "Conflict: this request was already processed. Retry with the same Idempotency-Key to get the original result.");
        }
        catch (Exception e)
        {
            log.LogError(e, "Unhandled error");
            await Write(ctx, 500, "Unexpected error. Quote the correlation id when contacting support.");
        }
    }

    private static async Task Write(HttpContext ctx, int status, string detail)
    {
        if (ctx.Response.HasStarted) return;
        ctx.Response.Clear();
        ctx.Response.StatusCode = status;
        var pd = new ProblemDetails { Status = status, Title = ((HttpStatusCode)status).ToString(), Detail = detail, Instance = ctx.Request.Path };
        pd.Extensions["correlationId"] = ctx.Items[CorrelationIdMiddleware.Header];
        ctx.Response.ContentType = "application/problem+json";
        await ctx.Response.WriteAsJsonAsync(pd);
    }
}

/// <summary>
/// Fixed-window rate limit per client IP on /api/**. Counters live in Redis (shared by all instances);
/// if Redis is down an in-memory counter is used, so the API never fails because of Redis.
/// </summary>
public class RateLimitMiddleware(RequestDelegate next, RedisGuard redis, IConfiguration config)
{
    private readonly int _limit = config.GetValue("RateLimit:PerMinute", 300);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _local = new();
    private static readonly Prometheus.Counter Rejected = Prometheus.Metrics.CreateCounter("shipguard_rate_limit_rejected_total", "Requests rejected with 429");

    public async Task Invoke(HttpContext ctx)
    {
        if (!ctx.Request.Path.StartsWithSegments("/api")) { await next(ctx); return; }
        var ip = ctx.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',')[0].Trim() ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var key = $"rl:{ip}:{DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60}";
        long count;
        var r = await redis.IncrementAsync(key, TimeSpan.FromSeconds(70));
        if (r is long n) count = n;
        else
        {
            if (_local.Count > 5000) _local.Clear();
            count = _local.AddOrUpdate(key, 1, (_, v) => v + 1);
        }
        ctx.Response.Headers["X-RateLimit-Limit"] = _limit.ToString();
        if (count > _limit)
        {
            Rejected.Inc();
            ctx.Response.StatusCode = 429;
            ctx.Response.Headers["Retry-After"] = "30";
            ctx.Response.ContentType = "application/problem+json";
            await ctx.Response.WriteAsJsonAsync(new ProblemDetails { Status = 429, Title = "Too Many Requests", Detail = "Rate limit exceeded. Try again in a moment." });
            return;
        }
        await next(ctx);
    }
}
