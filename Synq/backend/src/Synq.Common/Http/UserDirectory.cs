using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Synq.Common.Json;

namespace Synq.Common.Http;

/// <summary>Vartotojo vardas, kai jo dar nėra serviso projekcijoje (testuose pakeičiamas netikru).</summary>
public interface IUserDirectory
{
    /// <summary>
    /// Vardas iš Auth <c>GET /api/v1/users/{id}</c>, klausiant <paramref name="askingUserId"/> vardu (Auth atsako tik jei jie dalijasi workspace).
    /// Nepavyko / nerasta → null: vardas – tik rodymui, todėl dėl jo įvykio apdorojimas nestabdomas.
    /// </summary>
    Task<string?> DisplayNameAsync(Guid userId, Guid askingUserId, CancellationToken ct);
}

/// <summary>
/// Search ir Notification projekcijos vardus gauna iš <c>user.profile-updated</c>. Vartotojai, užsiregistravę anksčiau, nei
/// serviso eilė buvo sukurta, ten neatsiranda – tokiems vardas paklausiamas Auth (kaip Presence klausia Workspace narių
/// kviečiančiojo vardu). Vardinis klientas <see cref="ClientName"/>.
/// </summary>
public sealed class AuthUserDirectory(IHttpClientFactory clients, ILogger<AuthUserDirectory> logger) : IUserDirectory
{
    public const string ClientName = "auth";

    private sealed record PublicUser(Guid Id, string DisplayName);

    public async Task<string?> DisplayNameAsync(Guid userId, Guid askingUserId, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/users/{userId}");
            request.Headers.Add(SynqHeaders.UserId, askingUserId.ToString());
            using var response = await clients.CreateClient(ClientName).SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                return null;
            return (await response.Content.ReadFromJsonAsync<PublicUser>(SynqJson.Options, ct))?.DisplayName;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("User name lookup for {UserId} failed: {Error}", userId, ex.Message);
            return null;
        }
    }
}
