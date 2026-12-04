using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using Synq.Common.Contracts;
using Synq.TestKit;

namespace Synq.Messaging.Tests;

/// <summary>
/// Redis Messaging'ui tik siuntimo limitui. Jam neveikiant /health/ready lieka 200 (gateway neišmeta instancijų),
/// o žinutės siunčiamos (limitas "fail open").
/// </summary>
[Collection(InfrastructureCollection.Name)]
public sealed class RedisOutageTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private readonly MessagingHost _host = new(infra, configure: services =>
        services.AddSingleton<IConnectionMultiplexer>(_ =>
            // Uždarytas prievadas - Redis "nukritęs".
            ConnectionMultiplexer.Connect("127.0.0.1:1,abortConnect=false,connectTimeout=200,syncTimeout=500,asyncTimeout=500")));

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Ready_stays_200_and_messages_are_sent_when_redis_is_down()
    {
        var ready = await _host.Factory.CreateClient().GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        using var body = JsonDocument.Parse(await ready.Content.ReadAsStringAsync());
        Assert.Equal("DOWN", body.RootElement.GetProperty("checks").GetProperty("redis").GetString());
        Assert.Equal("UP", body.RootElement.GetProperty("checks").GetProperty("postgres").GetString());

        var alice = await _host.UserAsync("Alice");
        var workspace = await _host.WorkspaceAsync(alice);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice);
        var sent = await _host.ClientAs(alice).PostJsonAsync($"/api/v1/conversations/{channel}/messages",
            new { clientRequestId = Guid.NewGuid(), text = "be Redis" });
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
    }
}

/// <summary>
/// Redis, kuris priima jungtį, bet neatsako (pvz. sustabdytas konteineris tinkle) - patikra laukia iki laiko limito.
/// Gateway ready patikros limitas 2 s, todėl Messaging ready turi atsakyti greičiau, kitaip instancijos vis tiek
/// išmetamos.
/// </summary>
[Collection(InfrastructureCollection.Name)]
public sealed class RedisHangingTests : IAsyncLifetime
{
    private readonly TcpListener _blackhole = new(IPAddress.Loopback, 0);
    private readonly List<TcpClient> _accepted = [];
    private readonly MessagingHost _host;

    public RedisHangingTests(InfrastructureFixture infra)
    {
        _blackhole.Start();
        _ = AcceptForeverAsync();
        var port = ((IPEndPoint)_blackhole.LocalEndpoint).Port;
        _host = new MessagingHost(infra, configure: services =>
            services.AddSingleton<IConnectionMultiplexer>(_ =>
                ConnectionMultiplexer.Connect($"127.0.0.1:{port},abortConnect=false,connectTimeout=2000,syncTimeout=2000,asyncTimeout=2000")));
    }

    private async Task AcceptForeverAsync()
    {
        try
        {
            while (true)
                _accepted.Add(await _blackhole.AcceptTcpClientAsync());
        }
        catch (Exception)
        {
            // Listener sustabdytas.
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        _blackhole.Stop();
        foreach (var client in _accepted)
            client.Dispose();
    }

    [Fact]
    public async Task Ready_answers_200_within_gateway_probe_timeout_when_redis_hangs()
    {
        var client = _host.Factory.CreateClient();
        await client.GetAsync("/health/live");

        var started = System.Diagnostics.Stopwatch.StartNew();
        var ready = await client.GetAsync("/health/ready");
        started.Stop();

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.True(started.Elapsed < TimeSpan.FromMilliseconds(1500), $"ready took {started.ElapsedMilliseconds} ms");
        using var body = JsonDocument.Parse(await ready.Content.ReadAsStringAsync());
        Assert.Equal("DOWN", body.RootElement.GetProperty("checks").GetProperty("redis").GetString());

        // Veikianti instancija: multiplexer jau sukurtas, o Redis neatsako į PING.
        _host.Factory.Services.GetRequiredService<IConnectionMultiplexer>();
        started.Restart();
        var warm = await client.GetAsync("/health/ready");
        started.Stop();

        Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
        Assert.True(started.Elapsed < TimeSpan.FromMilliseconds(1500), $"warm ready took {started.ElapsedMilliseconds} ms");
    }
}
