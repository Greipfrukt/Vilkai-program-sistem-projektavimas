using System.Text.Json;
using StackExchange.Redis;
using Synq.Common.Errors;
using Synq.Common.Json;
using Synq.Common.Security;

namespace Synq.Gateway;

public sealed record ValidatedSession(Guid UserId, Guid SessionId, DateTime ExpiresAtUtc);

/// <summary>
/// Sesijos tokeno patikra (P-04): pirmiausia Redis cache (≤ 30 s), jei nėra – Auth
/// <c>POST /internal/v1/sessions/validate</c>, rezultatas įdedamas į cache.
/// <list type="bullet">
/// <item>Redis neveikia → tiesiai į Auth (lėčiau, bet veikia).</item>
/// <item>Auth neveikia / neatsako per 2 s → 503 DEPENDENCY_UNAVAILABLE (fail closed – niekada „įleisti, jei nežinome“).</item>
/// </list>
/// </summary>
public sealed class SessionValidator(
    IHttpClientFactory httpClients, IConnectionMultiplexer redis, TimeProvider time, ILogger<SessionValidator> logger)
{
    private sealed record ValidateResponse(bool Valid, Guid? UserId, Guid? SessionId, DateTime? ExpiresAtUtc);

    public async Task<ValidatedSession?> ValidateAsync(string token, CancellationToken ct)
    {
        var key = SessionCache.KeyForToken(token);

        var cached = await TryGetCachedAsync(key);
        if (cached is not null)
            return cached;

        var result = await CallAuthAsync(token, ct);
        if (result is not { Valid: true, UserId: { } userId, SessionId: { } sessionId, ExpiresAtUtc: { } expiresAt })
            return null;

        var session = new ValidatedSession(userId, sessionId, expiresAt);
        var ttl = expiresAt - time.GetUtcNow().UtcDateTime;
        if (ttl > SessionCache.Ttl)
            ttl = SessionCache.Ttl;
        if (ttl > TimeSpan.Zero)
            await TrySetCachedAsync(key, session, ttl);
        return session;
    }

    private async Task<ValidateResponse?> CallAuthAsync(string token, CancellationToken ct)
    {
        try
        {
            var client = httpClients.CreateClient("auth");
            using var response = await client.PostAsJsonAsync("/internal/v1/sessions/validate", new { token }, SynqJson.Options, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogError("Auth session validation returned {StatusCode}", (int)response.StatusCode);
                throw ApiException.DependencyUnavailable();
            }
            return await response.Content.ReadFromJsonAsync<ValidateResponse>(SynqJson.Options, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogError("Auth service unavailable for session validation: {Error}", ex.Message);
            throw ApiException.DependencyUnavailable();
        }
    }

    private async Task<ValidatedSession?> TryGetCachedAsync(string key)
    {
        try
        {
            var value = await redis.GetDatabase().StringGetAsync(key);
            return value.HasValue ? JsonSerializer.Deserialize<ValidatedSession>(value.ToString(), SynqJson.Options) : null;
        }
        catch (RedisException ex)
        {
            logger.LogWarning("Session cache read failed: {Error}", ex.Message);
            return null;
        }
    }

    private async Task TrySetCachedAsync(string key, ValidatedSession session, TimeSpan ttl)
    {
        try
        {
            await redis.GetDatabase().StringSetAsync(key, JsonSerializer.Serialize(session, SynqJson.Options), ttl);
        }
        catch (RedisException ex)
        {
            logger.LogWarning("Session cache write failed: {Error}", ex.Message);
        }
    }
}
