using Prometheus;
using StackExchange.Redis;

namespace ShipGuard.Api.Infrastructure;

/// <summary>
/// Thin wrapper over Redis where EVERY call is failure-tolerant: if Redis is down it returns null / false
/// instead of throwing. Redis is a cache + coordination layer, never the source of truth.
/// </summary>
public class RedisGuard(IConnectionMultiplexer redis, ILogger<RedisGuard> log)
{
    private static readonly Counter Errors = Metrics.CreateCounter("shipguard_redis_errors_total", "Redis calls that failed and fell back");

    private async Task<T?> Run<T>(Func<IDatabase, Task<T>> op)
    {
        try { return await op(redis.GetDatabase()); }
        catch (Exception e) when (e is RedisException or TimeoutException)
        {
            Errors.Inc();
            log.LogWarning("Redis unavailable, using fallback ({Type})", e.GetType().Name);
            return default;
        }
    }

    public Task<string?> GetAsync(string key) => Run(async db => (string?)await db.StringGetAsync(key));

    public async Task SetAsync(string key, string value, TimeSpan ttl) => await Run(async db => await db.StringSetAsync(key, value, ttl));

    /// <summary>SET key NX EX. true = we got it, false = already exists, null = Redis down.</summary>
    public async Task<bool?> SetIfAbsentAsync(string key, TimeSpan ttl)
    {
        try { return await redis.GetDatabase().StringSetAsync(key, "1", ttl, When.NotExists); }
        catch (Exception e) when (e is RedisException or TimeoutException) { Errors.Inc(); return null; }
    }

    /// <summary>INCR with an expiry on first use. null = Redis down.</summary>
    public async Task<long?> IncrementAsync(string key, TimeSpan ttl)
    {
        try
        {
            var db = redis.GetDatabase();
            var n = await db.StringIncrementAsync(key);
            if (n == 1) await db.KeyExpireAsync(key, ttl);
            return n;
        }
        catch (Exception e) when (e is RedisException or TimeoutException) { Errors.Inc(); return null; }
    }

    public async Task DeleteAsync(string key) => await Run(async db => await db.KeyDeleteAsync(key));
}
