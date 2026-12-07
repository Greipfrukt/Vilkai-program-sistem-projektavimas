using Synq.Common.Http;
using Synq.Messaging.Realtime;

namespace Synq.Messaging.Clients;

/// <summary>Ar WebSocket'o sesija dar galioja (atsijungimas, 24 h / 7 d. galiojimas).</summary>
public interface ISessionCheck
{
    /// <summary>true – galioja, false – nebegalioja (401), null – nežinoma (Auth nepasiekiamas).</summary>
    Task<bool?> IsActiveAsync(Guid userId, Guid sessionId, CancellationToken ct);
}

/// <summary>
/// Auth <c>GET /api/v1/sessions/current</c> vidiniame tinkle su gateway antraštėmis (X-User-Id, X-Session-Id).
/// Sesijos atšaukimo įvykio kontrakte nėra, todėl tikriname patys. Užklausa sesijos neprailgina (Auth jos nekeičia).
/// </summary>
public sealed class AuthSessionCheck(IHttpClientFactory clients, ILogger<AuthSessionCheck> logger) : ISessionCheck
{
    public const string ClientName = "auth";

    public async Task<bool?> IsActiveAsync(Guid userId, Guid sessionId, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/sessions/current");
            request.Headers.Add(SynqHeaders.UserId, userId.ToString());
            request.Headers.Add(SynqHeaders.SessionId, sessionId.ToString());
            using var response = await clients.CreateClient(ClientName).SendAsync(request, ct);
            return response.StatusCode switch
            {
                System.Net.HttpStatusCode.OK => true,
                System.Net.HttpStatusCode.Unauthorized => false,
                _ => null,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Session check unavailable: {Error}", ex.Message);
            return null;
        }
    }
}

/// <summary>
/// Atsijungus ar pasibaigus sesijai WebSocket uždaromas su 4001 (yaml: sign-out „closes its WebSockets“).
/// Tikrinama kas heartbeat (~10 s). Auth nepasiekiamas → prisijungimas lieka: jo gedimas neturi išmesti visų vartotojų.
/// </summary>
public sealed class SessionHooks(ISessionCheck sessions, ILogger<SessionHooks> logger) : IConnectionHooks
{
    // Fone: lėtas Auth neturi stabdyti WS kadrų apdorojimo.
    public Task OnHeartbeatAsync(WsConnection connection)
    {
        _ = CheckAsync(connection);
        return Task.CompletedTask;
    }

    private async Task CheckAsync(WsConnection connection)
    {
        try
        {
            if (await sessions.IsActiveAsync(connection.UserId, connection.SessionId, CancellationToken.None) == false)
            {
                logger.LogInformation("Session of WS {ConnectionId} is no longer valid", connection.Id);
                await connection.CloseAsync(CloseCodes.SessionInvalid, "Session is no longer valid");
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning("Session check failed for WS {ConnectionId}: {Error}", connection.Id, ex.Message);
        }
    }
}
