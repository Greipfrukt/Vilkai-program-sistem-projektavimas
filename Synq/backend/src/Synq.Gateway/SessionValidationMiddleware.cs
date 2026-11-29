using System.Text.RegularExpressions;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;
using Synq.Common.Errors;
using Synq.Common.Http;

namespace Synq.Gateway;

/// <summary>
/// Autentifikacija vienoje vietoje (P-04, FR-002):
/// <list type="number">
/// <item>pašalina kliento atsiųstas X-User-Id / X-Session-Id / X-Internal-Token (kitaip bet kas galėtų apsimesti kitu vartotoju);</item>
/// <item>vieši keliai (registracija, prisijungimas, kvietimo peržiūra) praleidžiami be sesijos;</item>
/// <item>kitiems: nėra cookie → 401 AUTH_REQUIRED; negaliojantis → 401 SESSION_EXPIRED;</item>
/// <item>galiojantis → prideda X-User-Id ir X-Session-Id, o patį cookie pašalina – servisai tokeno niekada nemato.</item>
/// </list>
/// Tas pats galioja ir WebSocket upgrade užklausai (/api/v1/ws).
/// </summary>
public sealed partial class SessionValidationMiddleware(RequestDelegate next, SessionValidator validator)
{
    private const string CookieName = "synq_session";

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        foreach (var header in SynqHeaders.TrustedOnly)
            request.Headers.Remove(header);

        if (!request.Path.StartsWithSegments("/api"))
        {
            await next(context);
            return;
        }

        var token = request.Cookies[CookieName];
        RemoveSessionCookie(request);

        if (IsPublic(request))
        {
            await next(context);
            return;
        }

        if (string.IsNullOrEmpty(token))
            throw ApiException.AuthRequired();

        var session = await validator.ValidateAsync(token, context.RequestAborted)
            ?? throw new ApiException(ErrorCodes.SessionExpired);

        request.Headers[SynqHeaders.UserId] = session.UserId.ToString();
        request.Headers[SynqHeaders.SessionId] = session.SessionId.ToString();
        await next(context);
    }

    /// <summary>Endpoint'ai su <c>security: []</c> Synq.yaml'e.</summary>
    private static bool IsPublic(HttpRequest request)
    {
        var path = request.Path.Value ?? "";
        return (HttpMethods.IsPost(request.Method) && path is "/api/v1/users" or "/api/v1/sessions")
            || (HttpMethods.IsGet(request.Method) && InvitationPreview().IsMatch(path));
    }

    /// <summary>Palieka kitus cookie (jei kada atsiras), pašalina tik synq_session.</summary>
    private static void RemoveSessionCookie(HttpRequest request)
    {
        if (!request.Headers.TryGetValue(HeaderNames.Cookie, out var values))
            return;

        var others = CookieHeaderValue.ParseList(values)
            .Where(c => !c.Name.Equals(CookieName, StringComparison.Ordinal))
            .Select(c => c.ToString())
            .ToArray();

        if (others.Length == 0)
            request.Headers.Remove(HeaderNames.Cookie);
        else
            request.Headers[HeaderNames.Cookie] = new StringValues(string.Join("; ", others));
    }

    [GeneratedRegex("^/api/v1/invitations/[A-Za-z0-9_-]{43}$")]
    private static partial Regex InvitationPreview();
}
