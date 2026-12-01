using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Synq.Common.Security;

namespace Synq.Auth.Domain;

/// <summary>
/// Nesėkmingi prisijungimai per 15 min → 429 RATE_LIMITED (P-05): 10 vienam el. paštui iš vieno IP ir 100 el. paštui iš visų IP.
/// IP rakte – kad svetimas žmogus, žinodamas el. paštą, negalėtų lengvai užblokuoti jo savininko.
/// Fiksuoto lango skaitliukas Redis'e: pirmoji nesėkmė sukuria raktą su 15 min TTL, kitos jį didina.
/// Redis, o ne atmintis – nes skaitliukas turi būti bendras visoms Auth instancijoms.
/// Raktai – hash, kad Redis'e nebūtų asmens duomenų.
/// </summary>
public sealed class LoginRateLimiter(IConnectionMultiplexer redis, ILogger<LoginRateLimiter> logger)
{
    public const int MaxFailuresPerIp = 10;
    public const int MaxFailuresTotal = 100;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>Grąžina, po kiek sekundžių bus galima bandyti, arba null – jei bandyti galima dabar.</summary>
    public async Task<int?> GetRetryAfterAsync(string email, string ip)
    {
        try
        {
            var db = redis.GetDatabase();
            foreach (var (key, max) in Limits(email, ip))
            {
                var failures = (int?)await db.StringGetAsync(key) ?? 0;
                if (failures < max)
                    continue;
                var ttl = await db.KeyTimeToLiveAsync(key) ?? Window;
                return Math.Max(1, (int)Math.Ceiling(ttl.TotalSeconds));
            }
            return null;
        }
        catch (RedisException ex)
        {
            // Sąmoningai „fail open“: Redis gedimas neturi užrakinti visų vartotojų.
            logger.LogWarning("Login rate limiter unavailable: {Error}", ex.Message);
            return null;
        }
    }

    public async Task RecordFailureAsync(string email, string ip)
    {
        try
        {
            var db = redis.GetDatabase();
            foreach (var (key, _) in Limits(email, ip))
            {
                var failures = await db.StringIncrementAsync(key);
                if (failures == 1)
                    await db.KeyExpireAsync(key, Window);
            }
        }
        catch (RedisException ex)
        {
            logger.LogWarning("Login rate limiter unavailable: {Error}", ex.Message);
        }
    }

    private static (RedisKey Key, int Max)[] Limits(string email, string ip) =>
        [(Key($"{email}|{ip}"), MaxFailuresPerIp), (Key(email), MaxFailuresTotal)];

    private static RedisKey Key(string value) => $"synq:login-failures:{SecureTokens.HashHex(value)}";
}
