using System.Net;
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
