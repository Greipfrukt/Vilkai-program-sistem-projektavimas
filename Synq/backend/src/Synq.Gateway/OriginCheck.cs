using Synq.Common.Errors;

namespace Synq.Gateway;

/// <summary>
/// Origin tikrinimas WebSocket upgrade'ui (P-04) – apsauga nuo cross-site WebSocket hijacking:
/// naršyklė WS užklausai visada prideda cookie, todėl svetimas puslapis galėtų atidaryti socket'ą mūsų vardu.
/// <para>
/// Leidžiama, jei Origin sutampa su hostu, kuriuo kreipiamasi (<c>http://localhost:8080</c>, arba
/// <c>http://localhost:5173</c> per Vite proxy), arba yra <c>Gateway:AllowedOrigins</c> sąraše.
/// iOS programėlė Origin nustato rankiniu būdu (žr. darbų planą „iOS integracijos pastabos“).
/// </para>
/// </summary>
public sealed class OriginCheck(RequestDelegate next, IConfiguration configuration)
{
    private readonly HashSet<string> _allowed = new(
        configuration.GetSection("Gateway:AllowedOrigins").Get<string[]>() ?? [],
        StringComparer.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext context)
    {
        if (IsWebSocketUpgrade(context.Request) && !IsAllowed(context.Request))
            throw ApiException.Forbidden();

        await next(context);
    }

    private bool IsAllowed(HttpRequest request)
    {
        var origin = request.Headers.Origin.ToString().TrimEnd('/');
        if (origin.Length == 0)
            return false;
        var sameHost = $"{request.Scheme}://{request.Host.Value}";
        return origin.Equals(sameHost, StringComparison.OrdinalIgnoreCase) || _allowed.Contains(origin);
    }

    private static bool IsWebSocketUpgrade(HttpRequest request) =>
        request.Headers.Upgrade.ToString().Equals("websocket", StringComparison.OrdinalIgnoreCase);
}
