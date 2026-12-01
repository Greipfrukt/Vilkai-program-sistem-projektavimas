using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Synq.Auth.Data.Entities;
using Synq.Common.Security;
using Synq.Common.Time;

namespace Synq.Auth.Domain;

/// <summary>
/// Sesijų taisyklės ir <c>synq_session</c> cookie (P-05).
/// <list type="bullet">
/// <item>Tokenas – 32 atsitiktiniai baitai base64url; DB saugomas tik SHA-256.</item>
/// <item>Galioja 24 h be veiklos (sliding) ir ne ilgiau nei 7 d. nuo prisijungimo (absolute).</item>
/// <item>Cookie: HttpOnly (JS jo nemato → XSS nepavogs), SameSite=Strict (CSRF apsauga), Path=/api.
/// Secure – iš konfigūracijos <c>Cookie:Secure</c> (lokaliai per http – false; iOS fiziniam įrenginiui per IP).</item>
/// </list>
/// </summary>
public sealed class SessionService(TimeProvider time, IConfiguration configuration)
{
    public const string CookieName = "synq_session";
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromHours(24);
    public static readonly TimeSpan AbsoluteTimeout = TimeSpan.FromDays(7);

    /// <summary>LastSeen atnaujinamas ne dažniau kaip kartą per minutę – kad kiekviena užklausa nedarytų DB rašymo.</summary>
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    private readonly bool _secureCookie = configuration.GetValue("Cookie:Secure", true);

    public (Session Session, string Token) Create(Guid userId)
    {
        var now = time.UtcNowMs();
        var token = SecureTokens.Generate();
        var session = new Session
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            TokenHash = SecureTokens.Hash(token),
            CreatedAtUtc = now,
            LastSeenAtUtc = now,
            AbsoluteExpiresAtUtc = now + AbsoluteTimeout,
        };
        return (session, token);
    }

    /// <summary>Ankstesnis iš idle (24 h) ir absoliutaus (7 d.) galiojimo.</summary>
    public static DateTime ExpiresAt(Session session)
    {
        var idle = session.LastSeenAtUtc + IdleTimeout;
        return idle < session.AbsoluteExpiresAtUtc ? idle : session.AbsoluteExpiresAtUtc;
    }

    public bool IsActive(Session session) =>
        session.RevokedAtUtc is null && ExpiresAt(session) > time.GetUtcNow().UtcDateTime;

    /// <summary>Pažymi veiklą (sliding expiry). Grąžina true, jei reikia išsaugoti pakeitimą.</summary>
    public bool Touch(Session session)
    {
        var now = time.UtcNowMs();
        if (now - session.LastSeenAtUtc < TouchInterval)
            return false;
        session.LastSeenAtUtc = now;
        return true;
    }

    public void WriteCookie(HttpResponse response, string token, Session session) =>
        response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = _secureCookie,
            SameSite = SameSiteMode.Strict,
            Path = "/api",
            // Cookie išlieka po naršyklės perkrovimo, bet ne ilgiau nei absoliutus sesijos galiojimas.
            Expires = session.AbsoluteExpiresAtUtc,
        });

    public void ClearCookie(HttpResponse response) =>
        response.Cookies.Delete(CookieName, new CookieOptions
        {
            HttpOnly = true,
            Secure = _secureCookie,
            SameSite = SameSiteMode.Strict,
            Path = "/api",
        });
}
