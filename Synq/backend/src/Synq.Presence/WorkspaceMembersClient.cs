using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Synq.Common.Errors;
using Synq.Common.Http;
using Synq.Common.Json;

namespace Synq.Presence;

/// <summary>Workspace narių sąrašas (testuose pakeičiamas).</summary>
public interface IWorkspaceMembers
{
    /// <summary>Narių id, matomi <paramref name="callerId"/> vardu. Ne narys → 403, nėra → 404, Workspace nepasiekiamas → 503.</summary>
    Task<IReadOnlyList<Guid>> ListAsync(Guid workspaceId, Guid callerId, Guid? callerSessionId, CancellationToken ct);
}

/// <summary>
/// Narių sąrašas iš Workspace (<c>GET /api/v1/workspaces/{id}/members</c>) kviečiančiojo vardu privačiame tinkle –
/// taip Workspace pats patikrina, ar kviečiantysis yra narys (taisyklės lieka AccessRules.cs). Puslapiuojama po 100.
/// </summary>
public sealed class WorkspaceMembersClient(IHttpClientFactory clients, ILogger<WorkspaceMembersClient> logger) : IWorkspaceMembers
{
    public const string ClientName = "workspace";
    private const int PageSize = 100;

    private sealed record MemberPage(List<JsonElement> Items, int Total);

    public async Task<IReadOnlyList<Guid>> ListAsync(Guid workspaceId, Guid callerId, Guid? callerSessionId, CancellationToken ct)
    {
        var result = new List<Guid>();
        for (var offset = 0; ; offset += PageSize)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/workspaces/{workspaceId}/members?offset={offset}&limit={PageSize}");
            request.Headers.Add(SynqHeaders.UserId, callerId.ToString());
            if (callerSessionId is { } s)
                request.Headers.Add(SynqHeaders.SessionId, s.ToString());

            HttpResponseMessage response;
            try
            {
                response = await clients.CreateClient(ClientName).SendAsync(request, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                logger.LogWarning("Workspace members unavailable: {Error}", ex.Message);
                throw ApiException.DependencyUnavailable();
            }

            using (response)
            {
                if (response.StatusCode switch
                    {
                        HttpStatusCode.OK => null,
                        HttpStatusCode.Forbidden => ApiException.Forbidden(),
                        HttpStatusCode.NotFound => ApiException.NotFound(),
                        _ => ApiException.DependencyUnavailable(),
                    } is { } error)
                    throw error;
                var page = await response.Content.ReadFromJsonAsync<MemberPage>(SynqJson.Options, ct)
                    ?? throw ApiException.DependencyUnavailable();
                result.AddRange(page.Items.Select(i => i.GetProperty("userId").GetGuid()));
                if (page.Items.Count < PageSize || result.Count >= page.Total)
                    return result;
            }
        }
    }
}
