using StackExchange.Redis;

namespace Synq.Messaging.Domain;

/// <summary>Siuntimo limitas vartotojui: 20 žinučių per 10 s (yaml „Limits“).</summary>
public interface ISendRateLimiter
{
    /// <summary>null – leidžiama; kitaip – po kiek sekundžių bandyti vėl (Retry-After).</summary>
    Task<int?> TryAcquireAsync(Guid userId, CancellationToken ct);
}

/// <summary>
/// Slankusis langas Redis'e (sorted set, Lua – atomiškai). Bendras abiem Messaging instancijoms, todėl
/// limitas nepriklauso nuo to, į kurią instanciją gateway nukreipė užklausą.
/// Redis nepasiekiamas → leidžiama (fail open): limitas – apsauga nuo piktnaudžiavimo, ne teisių patikra.
/// </summary>
public sealed class RedisSendRateLimiter(IConnectionMultiplexer redis, TimeProvider time, ILogger<RedisSendRateLimiter> logger)
    : ISendRateLimiter
{
    public const int Limit = 20;
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    private const string Script = """
        local key = KEYS[1]
        local now = tonumber(ARGV[1])
        local window = tonumber(ARGV[2])
        local limit = tonumber(ARGV[3])
        redis.call('ZREMRANGEBYSCORE', key, '-inf', now - window)
        if redis.call('ZCARD', key) >= limit then
          local oldest = redis.call('ZRANGE', key, 0, 0, 'WITHSCORES')
          return tonumber(oldest[2]) + window - now
        end
        redis.call('ZADD', key, now, ARGV[4])
        redis.call('PEXPIRE', key, window)
        return -1
        """;

    public async Task<int?> TryAcquireAsync(Guid userId, CancellationToken ct)
    {
        try
        {
            var now = time.GetUtcNow().ToUnixTimeMilliseconds();
            var result = (long)await redis.GetDatabase().ScriptEvaluateAsync(Script,
                [new RedisKey($"synq:messaging:send-rate:{userId}")],
                [now, (long)Window.TotalMilliseconds, Limit, Guid.NewGuid().ToString("N")]);
            return result < 0 ? null : Math.Max(1, (int)Math.Ceiling(result / 1000.0));
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            logger.LogWarning("Send rate limiter unavailable, allowing: {Error}", ex.Message);
            return null;
        }
    }
}
