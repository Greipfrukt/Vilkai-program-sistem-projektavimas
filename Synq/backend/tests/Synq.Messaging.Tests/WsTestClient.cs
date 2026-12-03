using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace Synq.Messaging.Tests;

/// <summary>Testinis WS klientas: fone skaito kadrus į eilę; leidžia laukti konkretaus tipo kadro ar uždarymo.</summary>
public sealed class WsTestClient : IAsyncDisposable
{
    private readonly WebSocket _socket;
    private readonly Channel<JsonElement> _frames = Channel.CreateUnbounded<JsonElement>();
    private readonly TaskCompletionSource<WebSocketCloseStatus?> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _reader;

    public WsTestClient(WebSocket socket)
    {
        _socket = socket;
        _reader = Task.Run(ReadLoopAsync);
    }

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    public Task SendAsync(string type, object payload, string? id = null) =>
        SendRawAsync(JsonSerializer.Serialize(new { type, payload, id }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    public Task SendRawAsync(string text) =>
        _socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>Laukia pirmo nurodyto tipo kadro (kitus praleidžia). Grąžina visą kadrą.</summary>
    public async Task<JsonElement> ReceiveAsync(string type, TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? DefaultTimeout);
        try
        {
            while (true)
            {
                var frame = await _frames.Reader.ReadAsync(cts.Token);
                if (frame.GetProperty("type").GetString() == type)
                    return frame;
            }
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"No '{type}' frame within {(timeout ?? DefaultTimeout).TotalSeconds} s.");
        }
        catch (ChannelClosedException)
        {
            throw new InvalidOperationException($"Socket closed ({_socket.CloseStatus}) before '{type}' frame.");
        }
    }

    /// <summary>Tikrina, kad per nurodytą laiką neateina nurodyto tipo kadras.</summary>
    public async Task AssertNoFrameAsync(string type, TimeSpan within)
    {
        using var cts = new CancellationTokenSource(within);
        try
        {
            while (true)
            {
                var frame = await _frames.Reader.ReadAsync(cts.Token);
                if (frame.GetProperty("type").GetString() == type)
                    throw new Xunit.Sdk.XunitException($"Unexpected '{type}' frame: {frame}");
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ChannelClosedException)
        {
        }
    }

    public async Task<WebSocketCloseStatus?> WaitForCloseAsync(TimeSpan? timeout = null) =>
        await _closed.Task.WaitAsync(timeout ?? DefaultTimeout);

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[256 * 1024];
        try
        {
            while (_socket.State == WebSocketState.Open)
            {
                var length = 0;
                WebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), CancellationToken.None);
                    length += result.Count;
                } while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Close)
                    break;
                _frames.Writer.TryWrite(JsonDocument.Parse(buffer.AsMemory(0, length)).RootElement.Clone());
            }
        }
        catch (Exception)
        {
        }
        finally
        {
            _frames.Writer.TryComplete();
            _closed.TrySetResult(_socket.CloseStatus);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_socket.State == WebSocketState.Open)
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", new CancellationTokenSource(TimeSpan.FromSeconds(2)).Token);
        }
        catch
        {
        }
        await Task.WhenAny(_reader, Task.Delay(2000));
        _socket.Dispose();
    }
}
