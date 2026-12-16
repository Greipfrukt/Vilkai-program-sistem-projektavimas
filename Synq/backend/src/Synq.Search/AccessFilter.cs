using System.Net.Http.Json;
using Synq.Common.Errors;
using Synq.Common.Json;

namespace Synq.Search;

/// <summary>Kuriuos pokalbius vartotojas gali skaityti (testuose pakeičiamas netikru).</summary>
public interface IAccessFilter
{
    /// <summary>
    /// Skaitomi pokalbiai workspace'e: kanalai (Workspace) ir DIRECT/GROUP (Messaging).
    /// Ne narys → 403 FORBIDDEN; nepavyko gauti atsakymo → 503 DEPENDENCY_UNAVAILABLE (fail closed, niekada „viskas“).
    /// </summary>
    Task<IReadOnlySet<Guid>> ReadableConversationsAsync(Guid workspaceId, Guid userId, CancellationToken ct);
}

/// <summary>
/// Search pats teisių nesprendžia (A-07): kiekvienai užklausai klausia
/// <c>GET /internal/v1/access</c> (workspace.read), <c>GET /internal/v1/workspaces/{id}/users/{userId}/channel-ids</c> (Workspace)
/// ir <c>GET /internal/v1/workspaces/{id}/users/{userId}/conversation-ids</c> (Messaging). Teisių taisyklės lieka AccessRules.cs.
/// Laiko riba 2 s (vardinis klientas), GET kartojamas vieną kartą po 200 ms; Messaging – pirmas veikiantis iš instancijų sąrašo.
/// </summary>
public sealed class AccessFilter(IHttpClientFactory clients, IConfiguration configuration, ILogger<AccessFilter> logger) : IAccessFilter
{
    public const string WorkspaceClient = "workspace";
    public const string MessagingClient = "messaging";

    private sealed record AccessDecision(bool Allowed);
    private sealed record ChannelIdList(List<Guid> ChannelIds);
    private sealed record ConversationIdList(List<Guid> ConversationIds);

    public async Task<IReadOnlySet<Guid>> ReadableConversationsAsync(Guid workspaceId, Guid userId, CancellationToken ct)
    {
        var accessTask = GetAsync<AccessDecision>(WorkspaceClient, [""],
            $"/internal/v1/access?userId={userId}&workspaceId={workspaceId}&action=workspace.read", ct);
        var channelsTask = GetAsync<ChannelIdList>(WorkspaceClient, [""],
            $"/internal/v1/workspaces/{workspaceId}/users/{userId}/channel-ids", ct);
        var conversationsTask = GetAsync<ConversationIdList>(MessagingClient, MessagingAddresses(),
            $"/internal/v1/workspaces/{workspaceId}/users/{userId}/conversation-ids", ct);
        await Task.WhenAll(accessTask, channelsTask, conversationsTask);

        if (!accessTask.Result.Allowed)
            throw ApiException.Forbidden();
        return channelsTask.Result.ChannelIds.Concat(conversationsTask.Result.ConversationIds).ToHashSet();
    }

    /// <summary>Messaging turi 2+ instancijas be bendro vidinio adreso: <c>Services:Messaging</c> – sąrašas per kablelį.</summary>
    private string[] MessagingAddresses() =>
        (configuration["Services:Messaging"] ?? "http://messaging-1:8080,http://messaging-2:8080")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private async Task<T> GetAsync<T>(string clientName, IReadOnlyList<string> baseAddresses, string path, CancellationToken ct)
    {
        var client = clients.CreateClient(clientName);
        Exception? last = null;
        foreach (var baseAddress in baseAddresses)
        {
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    var url = baseAddress.Length == 0 ? path : baseAddress.TrimEnd('/') + path;
                    using var response = await client.GetAsync(url, ct);
                    response.EnsureSuccessStatusCode();
                    return await response.Content.ReadFromJsonAsync<T>(SynqJson.Options, ct)
                        ?? throw new InvalidOperationException("Empty response.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    last = ex;
                    if (attempt == 1)
                        await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
                }
            }
        }

        logger.LogWarning("Access lookup {Path} failed: {Error}", path, last?.Message);
        throw ApiException.DependencyUnavailable();
    }
}
