using StackExchange.Redis;

namespace Synq.Presence;

/// <summary>Konfigūracija <c>Presence:*</c>.</summary>
public sealed class PresenceOptions
{
    /// <summary>Kiek laiko sesija laikoma gyva po paskutinio heartbeat (yaml: heartbeat kas 10 s, TTL 15 s).</summary>
    public int SessionTtlSec { get; set; } = 15;

    /// <summary>Kaip dažnai ieškoma pasibaigusių sesijų.</summary>
    public int SweepIntervalSec { get; set; } = 5;
}

public sealed record OfflineTransition(Guid UserId, DateTime LastSeenAtUtc);

public sealed record UserPresence(Guid UserId, bool Online, DateTime? LastSeenAtUtc);

/// <summary>
/// Presence būsena Redis'e (R-09, FR-020). Vartotojas ONLINE, kol turi bent vieną gyvą sesiją (WS prisijungimą).
/// <list type="bullet">
/// <item><c>synq:presence:user:{userId}</c> – ZSET sesijų su galiojimo pabaiga (ms);</item>
/// <item><c>synq:presence:expiry</c> – ZSET visų sesijų „userId:sessionId“ pagal galiojimo pabaigą (ExpiryWatcher'iui);</item>
/// <item><c>synq:presence:user:{userId}:ws</c> – vartotojo workspace'ai (presence.changed adresatai);</item>
/// <item><c>synq:presence:last-seen</c> – HASH userId → paskutinio matymo laikas (ms).</item>
/// </list>
/// Visi perėjimai (offline → online, online → offline) atliekami Lua skriptais – atomiškai, todėl
/// <c>presence.changed</c> publikuojamas tik kartą ir tik pasikeitus būsenai.
/// </summary>
public sealed class PresenceStore(IConnectionMultiplexer redis, PresenceOptions options, TimeProvider time)
{
    private const string ExpiryKey = "synq:presence:expiry";
    private const string LastSeenKey = "synq:presence:last-seen";

    private static string UserKey(Guid userId) => $"synq:presence:user:{userId}";
    private static string WorkspacesKey(Guid userId) => $"synq:presence:user:{userId}:ws";

    /// <summary>Grąžina 1, jei vartotojas ką tik tapo ONLINE (prieš tai neturėjo gyvų sesijų).</summary>
    private const string HeartbeatScript = """
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', ARGV[1])
        local before = redis.call('ZCARD', KEYS[1])
        redis.call('ZADD', KEYS[1], ARGV[2], ARGV[3])
        redis.call('PEXPIRE', KEYS[1], ARGV[4])
        redis.call('ZADD', KEYS[2], ARGV[2], ARGV[5])
        if before == 0 then return 1 else return 0 end
        """;

    /// <summary>Grąžina 1, jei pašalinus sesiją vartotojas tapo OFFLINE.</summary>
    private const string RemoveScript = """
        local removed = redis.call('ZREM', KEYS[1], ARGV[2])
        redis.call('ZREM', KEYS[2], ARGV[3])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', ARGV[1])
        if removed == 1 and redis.call('ZCARD', KEYS[1]) == 0 then
          redis.call('HSET', KEYS[3], ARGV[4], ARGV[1])
          return 1
        end
        return 0
        """;

    /// <summary>
    /// Pasibaigusios sesijos → grąžina {userId, lastSeenMs} poras tiems, kurie liko be gyvų sesijų.
    /// ZREM grąžinimo reikšmė užtikrina, kad tą pačią sesiją apdoros tik vienas kvietimas.
    /// </summary>
    private const string SweepScript = """
        local expired = redis.call('ZRANGEBYSCORE', KEYS[1], '-inf', ARGV[1], 'WITHSCORES', 'LIMIT', 0, 1000)
        local result = {}
        for i = 1, #expired, 2 do
          local member = expired[i]
          local score = expired[i + 1]
          if redis.call('ZREM', KEYS[1], member) == 1 then
            local sep = string.find(member, ':')
            local user = string.sub(member, 1, sep - 1)
            local session = string.sub(member, sep + 1)
            local userKey = ARGV[2] .. user
            local current = redis.call('ZSCORE', userKey, session)
            if current and tonumber(current) <= tonumber(ARGV[1]) then
              redis.call('ZREM', userKey, session)
            end
            redis.call('ZREMRANGEBYSCORE', userKey, '-inf', ARGV[1])
            if redis.call('ZCARD', userKey) == 0 then
              redis.call('HSET', KEYS[2], user, score)
              table.insert(result, user)
              table.insert(result, score)
            end
          end
        end
        return result
        """;

    private IDatabase Db => redis.GetDatabase();

    private long NowMs => time.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>Sesijos heartbeat. true – vartotojas tapo ONLINE.</summary>
    public async Task<bool> HeartbeatAsync(Guid userId, Guid sessionId, IReadOnlyCollection<Guid> workspaceIds)
    {
        var now = NowMs;
        var expiresAt = now + options.SessionTtlSec * 1000L;
        var result = (long)await Db.ScriptEvaluateAsync(HeartbeatScript,
            [UserKey(userId), ExpiryKey],
            [now, expiresAt, sessionId.ToString(), (long)TimeSpan.FromDays(1).TotalMilliseconds, $"{userId}:{sessionId}"]);

        if (workspaceIds.Count > 0)
        {
            var key = WorkspacesKey(userId);
            var batch = Db.CreateBatch();
            _ = batch.KeyDeleteAsync(key);
            _ = batch.SetAddAsync(key, workspaceIds.Select(w => (RedisValue)w.ToString()).ToArray());
            _ = batch.KeyExpireAsync(key, TimeSpan.FromDays(1));
            batch.Execute();
        }
        return result == 1;
    }

    /// <summary>Sesija uždaryta (socket'as užsidarė). Grąžina perėjimą į OFFLINE, jei tai buvo paskutinė sesija.</summary>
    public async Task<OfflineTransition?> RemoveAsync(Guid userId, Guid sessionId)
    {
        var now = NowMs;
        var result = (long)await Db.ScriptEvaluateAsync(RemoveScript,
            [UserKey(userId), ExpiryKey, LastSeenKey],
            [now, sessionId.ToString(), $"{userId}:{sessionId}", userId.ToString()]);
        return result == 1 ? new OfflineTransition(userId, FromMs(now)) : null;
    }

    /// <summary>Pasibaigusių sesijų paieška (ExpiryWatcher).</summary>
    public async Task<IReadOnlyList<OfflineTransition>> SweepAsync()
    {
        var raw = (RedisResult[])(await Db.ScriptEvaluateAsync(SweepScript,
            [ExpiryKey, LastSeenKey],
            [NowMs, "synq:presence:user:"]))!;
        var result = new List<OfflineTransition>();
        for (var i = 0; i + 1 < raw.Length; i += 2)
            if (Guid.TryParse((string?)raw[i], out var userId))
                result.Add(new OfflineTransition(userId, FromMs((long)double.Parse((string)raw[i + 1]!, System.Globalization.CultureInfo.InvariantCulture))));
        return result;
    }

    public async Task<IReadOnlyList<Guid>> WorkspacesOfAsync(Guid userId) =>
        (await Db.SetMembersAsync(WorkspacesKey(userId)))
            .Select(v => Guid.TryParse((string?)v, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .ToList();

    public async Task<IReadOnlyList<UserPresence>> GetAsync(IReadOnlyList<Guid> userIds)
    {
        var now = NowMs;
        var batch = Db.CreateBatch();
        var counts = userIds.Select(id => batch.SortedSetLengthAsync(UserKey(id), now, double.PositiveInfinity, Exclude.Start)).ToList();
        var lastSeen = userIds.Select(id => batch.HashGetAsync(LastSeenKey, id.ToString())).ToList();
        batch.Execute();
        await Task.WhenAll(counts.Cast<Task>().Concat(lastSeen));

        return userIds.Select((id, i) =>
        {
            var online = counts[i].Result > 0;
            var seen = lastSeen[i].Result;
            return new UserPresence(id, online, online || seen.IsNull ? null : FromMs((long)double.Parse((string)seen!, System.Globalization.CultureInfo.InvariantCulture)));
        }).ToList();
    }

    private static DateTime FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
}
