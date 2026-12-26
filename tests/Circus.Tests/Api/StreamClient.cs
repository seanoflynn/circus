using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Circus.Tests.Api;

internal sealed class StreamClient : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly ClientWebSocket _socket = new();

    public WebSocketCloseStatus? CloseStatus => _socket.CloseStatus;

    public string CloseReason => _socket.CloseStatusDescription;

    public static async Task<StreamClient> ConnectAsync(ApiServer server, string key = null)
    {
        var client = new StreamClient();
        if (key != null)
            client._socket.Options.SetRequestHeader("Authorization", $"Bearer {key}");

        await client._socket.ConnectAsync(new Uri($"ws://{server.Address.Authority}/v1/stream"),
            new CancellationTokenSource(Patience).Token);

        if (key != null)
            await client.ExpectAsync("authenticated");
        return client;
    }

    public Task SendAsync(object message) => SendTextAsync(JsonSerializer.Serialize(message));

    public Task SendTextAsync(string text) => _socket.SendAsync(Encoding.UTF8.GetBytes(text),
        WebSocketMessageType.Text, true, new CancellationTokenSource(Patience).Token);

    // Null once the server has closed.
    public async Task<JsonNode> ReceiveAsync()
    {
        using var deadline = new CancellationTokenSource(Patience);
        using var text = new MemoryStream();
        var buffer = new byte[8192];

        while (true)
        {
            var received = await _socket.ReceiveAsync(buffer, deadline.Token);
            if (received.MessageType == WebSocketMessageType.Close) return null;

            text.Write(buffer, 0, received.Count);
            if (received.EndOfMessage) return JsonNode.Parse(text.ToArray());
        }
    }

    public async Task<JsonNode> ExpectAsync(string type)
    {
        var message = await ReceiveAsync();
        var actual = message?["type"]?.GetValue<string>();

        return actual == type
            ? message
            : throw new InvalidOperationException($"expected {type} but got {message?.ToJsonString() ?? CloseReason}");
    }

    public ValueTask DisposeAsync()
    {
        _socket.Abort();
        _socket.Dispose();
        return ValueTask.CompletedTask;
    }
}
