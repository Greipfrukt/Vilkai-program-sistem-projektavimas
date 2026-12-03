using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Synq.Common.Json;
using Synq.Messaging.Data;
using Synq.Messaging.Realtime;

namespace Synq.Messaging.Clients;

/// <summary>Presence servisas (R-09): heartbeat PUT ir sesijos pabaiga DELETE.</summary>
public interface IPresenceClient
{
    Task HeartbeatAsync(Guid sessionId, Guid userId, IReadOnlyList<Guid> workspaceIds, CancellationToken ct);
    Task EndSessionAsync(Guid sessionId, Guid userId, CancellationToken ct);
}

public sealed class PresenceClient(IHttpClientFactory clients) : IPresenceClient
{
    public const string ClientName = "presence";

    public async Task HeartbeatAsync(Guid sessionId, Guid userId, IReadOnlyList<Guid> workspaceIds, CancellationToken ct)
    {
        using var response = await clients.CreateClient(ClientName)
            .PutAsJsonAsync($"/internal/v1/sessions/{sessionId}/heartbeat", new { userId, workspaceIds }, SynqJson.Options, ct);
        response.EnsureSuccessStatusCode();
    }

    public async Task EndSessionAsync(Guid sessionId, Guid userId, CancellationToken ct)
    {
        using var response = await clients.CreateClient(ClientName).DeleteAsync($"/internal/v1/sessions/{sessionId}?userId={userId}", ct);
        response.EnsureSuccessStatusCode();
    }
}

/// <summary>
/// WS gyvavimo ciklas → Presence (R-09): prisijungus ir kas heartbeat – PUT (TTL 15 s), uždarius socket'ą – DELETE.
/// Presence „sesija“ = WS prisijungimas (du skirtukai su tuo pačiu cookie – dvi sesijos, kad uždarius vieną vartotojas liktų ONLINE).
/// Presence nepasiekiamas → tik įspėjimas loge: tai neturi trukdyti susirašinėti; TTL pats išvalys pasenusias sesijas.
/// </summary>
public sealed class PresenceHooks(IPresenceClient presence, IServiceScopeFactory scopes, ILogger<PresenceHooks> logger) : IConnectionHooks
{
    // Fone: lėtas ar nepasiekiamas Presence neturi stabdyti WS kadrų apdorojimo.
    public Task OnOpenedAsync(WsConnection connection)
    {
        _ = HeartbeatAsync(connection);
        return Task.CompletedTask;
    }

    public Task OnHeartbeatAsync(WsConnection connection)
    {
        _ = HeartbeatAsync(connection);
        return Task.CompletedTask;
    }

    public async Task OnClosedAsync(WsConnection connection)
    {
        try
        {
            await presence.EndSessionAsync(connection.Id, connection.UserId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Presence end-session failed for {UserId}: {Error}", connection.UserId, ex.Message);
        }
    }

    private async Task HeartbeatAsync(WsConnection connection)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MessagingDbContext>();
            var workspaceIds = await db.WorkspaceMembers.AsNoTracking()
                .Where(m => m.UserId == connection.UserId && m.Active)
                .Select(m => m.WorkspaceId)
                .ToListAsync();
            await presence.HeartbeatAsync(connection.Id, connection.UserId, workspaceIds, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Presence heartbeat failed for {UserId}: {Error}", connection.UserId, ex.Message);
        }
    }
}
