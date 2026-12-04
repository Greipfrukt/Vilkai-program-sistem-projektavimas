using System.Net.Http.Json;
using Synq.Common.Contracts;
using Synq.Common.Errors;
using Synq.Common.Json;

namespace Synq.Messaging.Clients;

/// <summary>/internal/v1/access atsakymas (Workspace, P-09).</summary>
public sealed record AccessDecision(bool Allowed, WorkspaceRole? WorkspaceRole = null, bool? ChannelArchived = null);

/// <summary>Teisių klausimas Workspace servisui. Testuose pakeičiamas netikru.</summary>
public interface IWorkspaceAccess
{
    /// <summary>Nepavyko gauti atsakymo → <see cref="ApiException"/> 503 DEPENDENCY_UNAVAILABLE (fail closed).</summary>
    Task<AccessDecision> CheckAsync(Guid userId, Guid workspaceId, Guid? channelId, string action, CancellationToken ct);
}

public static class AccessActions
{
    public const string WorkspaceRead = "workspace.read";
    public const string ChannelRead = "channel.read";
    public const string ChannelWrite = "channel.write";
    public const string MessageModerate = "message.moderate";
}

/// <summary>
/// GET /internal/v1/access. Messaging pats teisių taisyklių nesprendžia – jos tik Workspace <c>AccessRules.cs</c>.
/// Laiko riba 2 s (vardinis klientas), idempotentiškas GET kartojamas vieną kartą po 200 ms (yaml „Error handling between services“).
/// Bet kokia klaida → 503, niekada „leidžiama“.
/// </summary>
public sealed class WorkspaceAccessClient(IHttpClientFactory clients, ILogger<WorkspaceAccessClient> logger) : IWorkspaceAccess
{
    public const string ClientName = "workspace";

    public async Task<AccessDecision> CheckAsync(Guid userId, Guid workspaceId, Guid? channelId, string action, CancellationToken ct)
    {
        var url = $"/internal/v1/access?userId={userId}&workspaceId={workspaceId}&action={Uri.EscapeDataString(action)}"
            + (channelId is { } c ? $"&channelId={c}" : "");

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await clients.CreateClient(ClientName).GetAsync(url, ct);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadFromJsonAsync<AccessDecision>(SynqJson.Options, ct)
                    ?? throw new InvalidOperationException("Empty access decision.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                if (attempt >= 2)
                {
                    logger.LogWarning("Access check failed ({Action}): {Error}", action, ex.Message);
                    throw ApiException.DependencyUnavailable();
                }
                await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
            }
        }
    }
}
