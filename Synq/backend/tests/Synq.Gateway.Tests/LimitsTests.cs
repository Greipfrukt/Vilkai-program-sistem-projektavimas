using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Synq.Gateway;
using Synq.TestKit;

namespace Synq.Gateway.Tests;

/// <summary>
/// Gateway limitai (P-04) per tikrą YARP: gateway veikia atmintyje, o „servisai“ – maža Kestrel programa šiame teste.
/// Sesija tikrinama per tikrą Redis ir netikrą Auth /internal/v1/sessions/validate.
/// </summary>
[Collection(InfrastructureCollection.Name)]
public sealed class LimitsTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private WebApplication _backend = null!;
    private string _backendUrl = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _backend = builder.Build();
        // Kiekvienas tokenas = atskira sesija (sessionId išvedamas iš tokeno).
        _backend.MapPost("/internal/v1/sessions/validate", async (HttpRequest request) =>
        {
            var body = await new StreamReader(request.Body).ReadToEndAsync();
            var token = body.Split('"')[3];
            var sessionId = new Guid(System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(token)));
            return Results.Json(new { valid = true, userId = Guid.NewGuid(), sessionId, expiresAtUtc = DateTime.UtcNow.AddHours(1) });
        });
        _backend.MapGet("/health/ready", () => Results.Ok());
        _backend.MapGet("/api/v1/users/me", () => Results.Ok(new { ok = true }));
        _backend.MapPost("/api/v1/workspaces", () => Results.Created());
        _backend.MapGet("/api/v1/notifications", async (CancellationToken ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
            return Results.Ok();
        });
        _backend.MapGet("/api/v1/ws", async (CancellationToken ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(12), ct);
            return Results.Ok();
        });
        await _backend.StartAsync();
        _backendUrl = _backend.Urls.Single();
    }

    public async Task DisposeAsync() => await _backend.DisposeAsync();

    private WebApplicationFactory<Program> Gateway(string? messagingAddress = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("Redis:Connection", infra.Redis.GetConnectionString());
            b.UseSetting("Services:Auth", _backendUrl);
            b.UseSetting("Internal:Token", ServiceFactory<Program>.InternalToken);
            foreach (var cluster in new[] { "auth", "workspace", "notification" })
                b.UseSetting($"ReverseProxy:Clusters:{cluster}:Destinations:d1:Address", _backendUrl);
            foreach (var cluster in new[] { "messaging", "messaging-ws" })
            {
                b.UseSetting($"ReverseProxy:Clusters:{cluster}:Destinations:messaging-1:Address", messagingAddress ?? _backendUrl);
                b.UseSetting($"ReverseProxy:Clusters:{cluster}:Destinations:messaging-2:Address", messagingAddress ?? _backendUrl);
                b.UseSetting($"ReverseProxy:Clusters:{cluster}:HealthCheck:Active:Interval", "00:00:01");
            }
        });

    private static HttpClient WithSession(WebApplicationFactory<Program> gateway, string token)
    {
        var client = gateway.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", $"synq_session={token}");
        return client;
    }

    [Fact]
    public async Task More_than_300_requests_per_minute_per_session_get_429_with_Retry_After()
    {
        await using var gateway = Gateway();
        var token = Guid.NewGuid().ToString("N");
        var client = WithSession(gateway, token);

        for (var i = 0; i < Limits.RequestsPerMinute; i++)
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/users/me")).StatusCode);

        var limited = await client.GetAsync("/api/v1/users/me");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("RATE_LIMITED", (await limited.ReadErrorAsync()).Code);
        Assert.True(limited.Headers.RetryAfter?.Delta > TimeSpan.Zero);

        // Kita sesija – savas limitas; suklastotas X-Session-Id limito neapeina.
        Assert.Equal(HttpStatusCode.OK, (await WithSession(gateway, Guid.NewGuid().ToString("N")).GetAsync("/api/v1/users/me")).StatusCode);
        client.DefaultRequestHeaders.Add("X-Session-Id", Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/v1/users/me")).StatusCode);
    }

    [Fact]
    public async Task Body_over_64_KiB_is_413()
    {
        await using var gateway = Gateway();
        var client = WithSession(gateway, Guid.NewGuid().ToString("N"));

        var ok = await client.PostAsync("/api/v1/workspaces", Json((int)Limits.MaxBodyBytes));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);

        var tooLarge = await client.PostAsync("/api/v1/workspaces", Json((int)Limits.MaxBodyBytes + 1));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        Assert.Equal("PAYLOAD_TOO_LARGE", (await tooLarge.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Slow_service_gives_504_but_websocket_route_is_not_cut()
    {
        await using var gateway = Gateway();
        var client = WithSession(gateway, Guid.NewGuid().ToString("N"));
        client.Timeout = TimeSpan.FromSeconds(30);

        var started = DateTime.UtcNow;
        var slow = await client.GetAsync("/api/v1/notifications");
        Assert.Equal(HttpStatusCode.GatewayTimeout, slow.StatusCode);
        Assert.Equal("GATEWAY_TIMEOUT", (await slow.ReadErrorAsync()).Code);
        Assert.InRange(DateTime.UtcNow - started, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(14));

        // /api/v1/ws – ilgalaikis ryšys, 10 s riba jam netaikoma.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/ws")).StatusCode);
    }

    [Fact]
    public async Task No_healthy_messaging_instance_gives_503_with_Retry_After_5()
    {
        await using var gateway = Gateway(messagingAddress: $"http://127.0.0.1:{FreePort()}");
        var client = WithSession(gateway, Guid.NewGuid().ToString("N"));

        HttpResponseMessage response = null!;
        for (var i = 0; i < 40; i++)
        {
            response = await client.GetAsync("/api/v1/messages/00000000-0000-0000-0000-000000000001");
            if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                break;
            await Task.Delay(500);
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(5), response.Headers.RetryAfter?.Delta);
        Assert.Equal("DEPENDENCY_UNAVAILABLE", (await response.ReadErrorAsync()).Code);
    }

    private static StringContent Json(int totalBytes)
    {
        const string prefix = "{\"name\":\"";
        const string suffix = "\"}";
        return new StringContent(prefix + new string('a', totalBytes - prefix.Length - suffix.Length) + suffix, Encoding.UTF8, "application/json");
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
