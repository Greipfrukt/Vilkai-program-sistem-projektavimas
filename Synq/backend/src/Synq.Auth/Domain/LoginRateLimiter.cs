using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Synq.Common.Security;

namespace Synq.Auth.Domain;

/// <summary>
/// 10 nesėkmingų prisijungimų per 15 min vienam el. paštui → 429 RATE_LIMITED (P-05).
/// Fiksuoto lango skaitliukas Redis'e: pirmoji nesėkmė sukuria raktą su 15 min TTL, kitos jį didina.
/// Redis, o ne atmintis – nes skaitliukas turi būti bendras visoms Auth instancijoms.
/// Raktas – el. pašto hash, kad Redis'e nebūtų asmens duomenų.
/// </summary>
public sealed class LoginRateLimiter(IConnectionMultiplexer redis, ILogger<LoginRateLimiter> logger)
{
    public const int MaxFailures = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>Grąžina, po kiek sekundžių bus galima bandyti, arba null – jei bandyti galima dabar.</summary>
    public async Task<int?> GetRetryAfterAsync(string email)
    {
        try
        {
            var db = redis.GetDatabase();
            var key = Key(email);
            var failures = (int?)await db.StringGetAsync(key) ?? 0;
            if (failures < MaxFailures)
                return null;
            var ttl = await db.KeyTimeToLiveAsync(key) ?? Window;
            return Math.Max(1, (int)Math.Ceiling(ttl.TotalSeconds));
        }
        catch (RedisException ex)
        {
            // Sąmoningai „fail open“: Redis gedimas neturi užrakinti visų vartotojų.
            logger.LogWarning("Login rate limiter unavailable: {Error}", ex.Message);
            return null;
        }
    }

    public async Task RecordFailureAsync(string email)
    {
        try
        {
            var db = redis.GetDatabase();
            var key = Key(email);
            var failures = await db.StringIncrementAsync(key);
            if (failures == 1)
                await db.KeyExpireAsync(key, Window);
        }
        catch (RedisException ex)
        {
            logger.LogWarning("Login rate limiter unavailable: {Error}", ex.Message);
        }
    }

    private static RedisKey Key(string email) => $"synq:login-failures:{SecureTokens.HashHex(email)}";
}
