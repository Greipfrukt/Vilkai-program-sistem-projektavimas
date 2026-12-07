using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Synq.Common.Contracts;
using Synq.Messaging.Domain;
using Synq.TestKit;

namespace Synq.Messaging.Tests;

/// <summary>
/// Du to paties clientRequestId siuntimai lygiagrečiai: abu praeina pradinę idempotencijos patikrą, originalas
/// įrašomas, o pakartojimas gauna limitą. Pakartojimas turi gauti originalią žinutę, ne 429.
/// </summary>
[Collection(InfrastructureCollection.Name)]
public sealed class ConcurrentRetryTests : IAsyncLifetime
{
    private readonly GatedLimiter _limiter = new();
    private readonly MessagingHost _host;

    public ConcurrentRetryTests(InfrastructureFixture infra) =>
        _host = new MessagingHost(infra, configure: services => services.AddSingleton<ISendRateLimiter>(_limiter));

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Retry_that_hits_rate_limit_after_original_committed_gets_the_original()
    {
        var alice = await _host.UserAsync("Alice");
        var workspace = await _host.WorkspaceAsync(alice);
        var channel = await _host.ChannelAsync(workspace, ChannelVisibility.Public, alice);
        var client = _host.ClientAs(alice);
        var requestId = Guid.NewGuid();
        object Body() => new { clientRequestId = requestId, text = "vieną kartą" };

        // Originalas laukia ties limitu (1-as kvietimas), pakartojimas (2-as) taip pat jau praėjęs idempotencijos patikrą.
        var original = client.PostJsonAsync($"/api/v1/conversations/{channel}/messages", Body());
        await _limiter.FirstCalled.Task;
        var retry = client.PostJsonAsync($"/api/v1/conversations/{channel}/messages", Body());
        await _limiter.SecondCalled.Task;

        _limiter.ReleaseFirst.SetResult();
        var created = await original;
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        _limiter.ReleaseSecond.SetResult();
        var replay = await retry;
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(
            (await created.ReadJsonAsync()).GetProperty("id").GetGuid(),
            (await replay.ReadJsonAsync()).GetProperty("id").GetGuid());
    }

    /// <summary>1-as kvietimas leidžiamas, 2-as - limitas; abu laukia testo signalo.</summary>
    private sealed class GatedLimiter : ISendRateLimiter
    {
        private int _calls;
        public TaskCompletionSource FirstCalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondCalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirst { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseSecond { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<int?> TryAcquireAsync(Guid userId, CancellationToken ct)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                FirstCalled.SetResult();
                await ReleaseFirst.Task;
                return null;
            }
            SecondCalled.SetResult();
            await ReleaseSecond.Task;
            return 5;
        }
    }
}
