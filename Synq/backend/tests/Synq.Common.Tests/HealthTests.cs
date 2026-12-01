using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Synq.Common.Events;
using Synq.Common.Health;

namespace Synq.Common.Tests;

public class HealthTests
{
    [Fact]
    public async Task Ready_stays_200_and_reports_rabbitmq_down_when_broker_is_unreachable()
    {
        var (status, body, _) = await GetReadyAsync(UnusedPort(), (checks, _) => checks.AddRabbitMqCheck());

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("UP", body.GetProperty("status").GetString());
        Assert.Equal("DOWN", body.GetProperty("checks").GetProperty("rabbitmq").GetString());
    }

    [Fact]
    public async Task Ready_is_503_when_postgres_is_unreachable()
    {
        var (status, body, _) = await GetReadyAsync(UnusedPort(), (checks, config) => checks.AddPostgresCheck(config));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("DOWN", body.GetProperty("status").GetString());
        Assert.Equal("DOWN", body.GetProperty("checks").GetProperty("postgres").GetString());
    }

    [Fact]
    public async Task Ready_answers_within_gateway_timeout_when_broker_hangs()
    {
        // Priima TCP jungtį, bet niekada neatsako į AMQP handshake.
        using var silentBroker = new TcpListener(IPAddress.Loopback, 0);
        silentBroker.Start();
        var port = ((IPEndPoint)silentBroker.LocalEndpoint).Port;

        var (status, body, elapsed) = await GetReadyAsync(port, (checks, _) => checks.AddRabbitMqCheck());

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("DOWN", body.GetProperty("checks").GetProperty("rabbitmq").GetString());
        Assert.True(elapsed < TimeSpan.FromSeconds(2), $"Took {elapsed}");
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body, TimeSpan Elapsed)> GetReadyAsync(
        int port, Action<IHealthChecksBuilder, IConfiguration> addChecks)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RabbitMq:Host"] = "127.0.0.1",
            ["RabbitMq:Port"] = port.ToString(),
            ["ConnectionStrings:Postgres"] = $"Host=127.0.0.1;Port={port};Database=x;Username=x;Password=x;Pooling=false",
        });
        builder.Services.AddSynqRabbitMq(builder.Configuration, "health-tests");
        addChecks(builder.Services.AddSynqHealth(), builder.Configuration);

        await using var app = builder.Build();
        app.MapSynqHealth();
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var stopwatch = Stopwatch.StartNew();
        using var response = await client.GetAsync("/health/ready");
        var elapsed = stopwatch.Elapsed;
        var body = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
        return (response.StatusCode, body, elapsed);
    }

    private static int UnusedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
