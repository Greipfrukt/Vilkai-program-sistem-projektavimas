using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using Synq.Auth.Data;
using Synq.Auth.Domain;
using Synq.Common.Errors;
using Synq.Common.Http;
using Synq.Common.Security;
using Synq.Common.Time;

namespace Synq.Auth.Api;

/// <summary>POST /sessions, GET/DELETE /sessions/current (P-05, FR-001, FR-002).</summary>
public static class SessionsEndpoints
{
    public static void MapSessionsEndpoints(this IEndpointRouteBuilder app)
    {
        var sessions = app.MapGroup("/api/v1/sessions");
        sessions.MapPost("", SignIn);
        sessions.MapGet("/current", GetCurrent);
        sessions.MapDelete("/current", SignOut);
    }

    private static async Task<IResult> SignIn(
        SignInRequest request, AuthDbContext db, PasswordHasher hasher, SessionService sessions,
        LoginRateLimiter rateLimiter, HttpContext http, CancellationToken ct)
    {
        var v = new Validator();
        var email = v.Email("email", request.Email);
        var password = v.Password("password", request.Password, min: 1, max: 128);
        v.ThrowIfInvalid();

        var ip = ClientIp(http);
        if (await rateLimiter.GetRetryAfterAsync(email, ip) is { } retryAfter)
            throw new ApiException(ErrorCodes.RateLimited, retryAfterSeconds: retryAfter);

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null)
            hasher.VerifyDummy(password);

        if (user is null || !hasher.Verify(password, user.PasswordHash))
        {
            await rateLimiter.RecordFailureAsync(email, ip);
            // Tas pats atsakymas neteisingam el. paštui ir slaptažodžiui – neatskleidžiame, kurie el. paštai užregistruoti.
            throw new ApiException(ErrorCodes.InvalidCredentials);
        }

        var (session, token) = sessions.Create(user.Id);
        db.Sessions.Add(session);
        await db.SaveChangesAsync(ct);

        sessions.WriteCookie(http.Response, token, session);
        return Results.Created((string?)null, SessionInfoDto.From(session, user));
    }

    /// <summary>Auth mato tik gateway jungtį; tikrą kliento IP YARP įrašo paskutinį į X-Forwarded-For.</summary>
    private static string ClientIp(HttpContext http) =>
        http.Request.Headers["X-Forwarded-For"].ToString().Split(',')[^1].Trim() is { Length: > 0 } ip
            ? ip
            : http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static async Task<IResult> GetCurrent(AuthDbContext db, SessionService sessions, HttpContext http, CancellationToken ct)
    {
        var sessionId = http.RequireSessionId();
        var session = await db.Sessions.Include(s => s.User).AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null || !sessions.IsActive(session))
            throw new ApiException(ErrorCodes.SessionExpired);
        return Results.Ok(SessionInfoDto.From(session, session.User));
    }

    /// <summary>
    /// Atsijungimas: sesija atšaukiama DB ir jos įrašas ištrinamas iš gateway cache <i>prieš</i> atsakant –
    /// kitaip senas cookie dar iki 30 s veiktų per gateway cache.
    /// </summary>
    private static async Task<IResult> SignOut(
        AuthDbContext db, SessionService sessions, IConnectionMultiplexer redis, TimeProvider time,
        ILoggerFactory loggers, HttpContext http, CancellationToken ct)
    {
        var sessionId = http.RequireSessionId();
        var session = await db.Sessions.FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null || session.RevokedAtUtc is not null)
            throw new ApiException(ErrorCodes.SessionExpired);

        session.RevokedAtUtc = time.UtcNowMs();
        await db.SaveChangesAsync(ct);

        try
        {
            await redis.GetDatabase().KeyDeleteAsync(SessionCache.KeyForTokenHash(session.TokenHash));
        }
        catch (RedisException ex)
        {
            // Sesija DB jau atšaukta; blogiausiu atveju gateway cache įrašas pasibaigs per SessionCache.Ttl (30 s).
            loggers.CreateLogger("Synq.Auth.SignOut").LogError("Could not evict session cache: {Error}", ex.Message);
        }

        sessions.ClearCookie(http.Response);
        return Results.NoContent();
    }
}
