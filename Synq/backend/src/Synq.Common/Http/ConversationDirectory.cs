using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Synq.Common.Contracts;
using Synq.Common.Json;

namespace Synq.Common.Http;

/// <summary>Pokalbio tipas, pavadinimas ir dalyviai iš Messaging <c>GET /api/v1/conversations/{id}</c>.</summary>
public sealed record ConversationInfo(Guid Id, Guid WorkspaceId, ConversationType Type, string Name, IReadOnlyList<UserRef>? Participants);

/// <summary>Pokalbio duomenys, kai jo nėra serviso projekcijoje (testuose pakeičiamas netikru).</summary>
public interface IConversationDirectory
{
    /// <summary>
    /// Pokalbis <paramref name="askingUserId"/> vardu (Messaging pats patikrina, ar jis gali jį matyti).
    /// Nerastas / neleidžiamas → null; Messaging nepasiekiamas → <see cref="HttpRequestException"/>.
    /// </summary>
    Task<ConversationInfo?> GetAsync(Guid conversationId, Guid askingUserId, CancellationToken ct);
}

/// <summary>
/// Search ir Notification pokalbių tipą gauna iš <c>conversation.created</c>. Pokalbiai, sukurti anksčiau nei atsirado
/// serviso eilė (arba kurių įvykis prarastas), projekcijoje nežinomi – tokiems paklausiama Messaging kviečiančiojo vardu
/// (kaip Presence klausia Workspace narių). Messaging turi 2+ instancijas be bendro vidinio adreso:
/// <c>Services:Messaging</c> – adresų sąrašas per kablelį, bandoma iš eilės.
/// </summary>
public sealed class MessagingConversationDirectory(
    IHttpClientFactory clients, IConfiguration configuration, ILogger<MessagingConversationDirectory> logger) : IConversationDirectory
{
    public const string ClientName = "messaging";

    public async Task<ConversationInfo?> GetAsync(Guid conversationId, Guid askingUserId, CancellationToken ct)
    {
        var client = clients.CreateClient(ClientName);
        Exception? last = null;
        foreach (var baseAddress in Addresses(configuration))
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseAddress.TrimEnd('/')}/api/v1/conversations/{conversationId}");
                request.Headers.Add(SynqHeaders.UserId, askingUserId.ToString());
                using var response = await client.SendAsync(request, ct);
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
                    return null;
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadFromJsonAsync<ConversationInfo>(SynqJson.Options, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                last = ex;
            }
        }

        logger.LogWarning("Conversation lookup {ConversationId} failed: {Error}", conversationId, last?.Message);
        throw new HttpRequestException($"Messaging unavailable for conversation {conversationId}.", last);
    }

    public static string[] Addresses(IConfiguration configuration) =>
        (configuration["Services:Messaging"] ?? "http://messaging-1:8080,http://messaging-2:8080")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
