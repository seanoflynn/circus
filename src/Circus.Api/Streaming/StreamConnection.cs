using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Circus.Api.Contracts;
using Circus.Api.Venues;
using Circus.Hosting;

namespace Circus.Api.Streaming;

// One client. Reading and writing are separate loops, and the venue only ever adds to the queue
// between them, so no client can make a venue wait.
public sealed class StreamConnection(WebSocket socket, VenueDirectory directory, StreamOptions options,
    ILogger logger)
{
    private const int MaxMessageBytes = 4096;

    private static readonly TimeSpan AuthenticateWithin = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CloseWithin = TimeSpan.FromSeconds(2);

    private readonly Channel<ServerMessage> _outbound = 
        Channel.CreateBounded<ServerMessage>(options.QueueCapacity);
    private readonly CancellationTokenSource _closing = new();
    private readonly Dictionary<(StreamChannel Channel, string? Symbol), IDisposable> _subscriptions = new();
    private readonly byte[] _buffer = new byte[MaxMessageBytes];

    private (WebSocketCloseStatus Status, string Reason) _close = (WebSocketCloseStatus.NormalClosure, "bye");

    public async Task RunAsync(Participant? participant, CancellationToken stopping)
    {
        using var stopped = stopping.Register(() => Close(WebSocketCloseStatus.EndpointUnavailable, "shutting down"));

        var writing = WriteAsync();

        try
        {
            participant ??= await AuthenticateAsync();
            if (participant == null) return;

            Send(new Authenticated(participant.CompanyId));
            _ = CloseWithVenueAsync(participant.Venue.Host);

            await ReadAsync(participant);
        }
        catch (WebSocketException)
        {
            // The client went away without saying so, or this side gave up on it.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "A stream failed");
            Close(WebSocketCloseStatus.InternalServerError, "something went wrong");
        }
        finally
        {
            Close(WebSocketCloseStatus.NormalClosure, "bye");

            if (participant != null)
                await UnsubscribeAllAsync(participant);

            await writing;
        }
    }

    // A client that cannot keep up is dropped rather than skipped over: a gap it did not notice would
    // leave it trading on a book that is wrong.
    private void Send(ServerMessage message)
    {
        if (!_outbound.Writer.TryWrite(message))
            Close(WebSocketCloseStatus.PolicyViolation, "too slow: reconnect for a new snapshot");
    }

    // The first reason given is the one the client hears. Reads are never cancelled, because that
    // drops the socket before the reason is sent: the client's answer ends them, or the abort does.
    private void Close(WebSocketCloseStatus status, string reason)
    {
        lock (_closing)
        {
            if (_closing.IsCancellationRequested) return;

            _close = (status, reason);

            // Asynchronously, because this may be the venue's turn and what it wakes is not the venue's work.
            _ = _closing.CancelAsync();
        }

        _ = AbortLaterAsync();
    }

    private async Task AbortLaterAsync()
    {
        await Task.Delay(CloseWithin);
        socket.Abort();
    }

    // A venue that stops has nothing more to say, and a client should not have to guess.
    private async Task CloseWithVenueAsync(VenueHost host)
    {
        try
        {
            await host.Completion.WaitAsync(_closing.Token);
            Close(WebSocketCloseStatus.EndpointUnavailable, "the venue has stopped");
        }
        catch (OperationCanceledException)
        {
            // The connection ended first.
        }
    }

    private async Task<Participant?> AuthenticateAsync()
    {
        var receiving = ReceiveAsync();

        if (await Task.WhenAny(receiving, Task.Delay(AuthenticateWithin, _closing.Token)) == receiving)
        {
            try
            {
                if (await receiving is Authenticate {ApiKey: var key} &&
                    directory.Authenticate(key) is { } participant)
                    return participant;
            }
            catch (JsonException)
            {
                // Treated as a key that never came.
            }
        }

        Close(WebSocketCloseStatus.PolicyViolation, "send a valid API key first");
        return null;
    }

    private async Task ReadAsync(Participant participant)
    {
        while (true)
        {
            ClientMessage? message;
            try
            {
                message = await ReceiveAsync();
            }
            catch (JsonException)
            {
                Send(new StreamError("invalidMessage", "that is not a message this stream understands"));
                continue;
            }

            if (message == null) return;

            await HandleAsync(message, participant);
        }
    }

    private async Task HandleAsync(ClientMessage message, Participant participant)
    {
        switch (message)
        {
            case Subscribe subscribe when Problem(subscribe.Channel, subscribe.Symbol, participant) is { } error:
                Send(error);
                break;

            case Subscribe subscribe:
                await SubscribeAsync((subscribe.Channel, subscribe.Symbol), participant);
                break;

            case Unsubscribe unsubscribe:
                if (_subscriptions.Remove((unsubscribe.Channel, unsubscribe.Symbol), out var subscription))
                    await OnVenueAsync(participant, subscription.Dispose);

                Send(new Unsubscribed(unsubscribe.Channel, unsubscribe.Symbol));
                break;

            default:
                Send(new StreamError("invalidMessage", "this stream already knows who you are"));
                break;
        }
    }

    private static StreamError? Problem(StreamChannel channel, string? symbol, Participant participant) =>
        channel switch
        {
            StreamChannel.Orders when symbol != null =>
                new StreamError("invalidMessage", "the orders channel covers every instrument, so takes no symbol"),
            StreamChannel.MarketData when symbol == null =>
                new StreamError("invalidMessage", "the marketData channel needs a symbol"),
            StreamChannel.MarketData when !participant.Venue.Instruments.ContainsKey(symbol!) =>
                new StreamError("unknownInstrument", $"no instrument called {symbol} in this venue"),
            _ => null
        };

    private async Task SubscribeAsync((StreamChannel Channel, string? Symbol) key, Participant participant)
    {
        if (_subscriptions.ContainsKey(key))
        {
            Send(new StreamError("alreadySubscribed", "unsubscribe first to be sent a new snapshot"));
            return;
        }

        await OnVenueAsync(participant, () => _subscriptions[key] = key.Channel == StreamChannel.Orders
            ? participant.Venue.OrdersOf(participant.CompanyId).Subscribe(Send)
            : participant.Venue.MarketOf(key.Symbol!).Subscribe(Send));
    }

    private async Task UnsubscribeAllAsync(Participant participant)
    {
        var subscriptions = _subscriptions.Values.ToList();
        if (subscriptions.Count == 0) return;

        await OnVenueAsync(participant, () => subscriptions.ForEach(s => s.Dispose()));
    }

    // Subscribing cannot be refused half way and unsubscribing cannot be skipped, so a busy venue is
    // asked again. A stopped one has no subscribers left to care about.
    private static async Task OnVenueAsync(Participant participant, Action work)
    {
        while (true)
        {
            try
            {
                await participant.Venue.Host.InvokeAsync(_ => work());
                return;
            }
            catch (VenueBusyException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(10));
            }
            catch (VenueStoppedException)
            {
                return;
            }
        }
    }

    // Null when the client has closed.
    private async Task<ClientMessage?> ReceiveAsync()
    {
        var length = 0;

        while (true)
        {
            var received = await socket.ReceiveAsync(_buffer.AsMemory(length), CancellationToken.None);

            if (received.MessageType == WebSocketMessageType.Close) return null;

            length += received.Count;
            if (received.EndOfMessage) break;

            if (length == _buffer.Length)
            {
                Close(WebSocketCloseStatus.MessageTooBig, "that message is too long");
                return null;
            }
        }

        try
        {
            return JsonSerializer.Deserialize<ClientMessage>(_buffer.AsSpan(0, length), ApiJson.Options)
                   ?? throw new JsonException("null is not a message");
        }
        catch (NotSupportedException ex)
        {
            throw new JsonException("a message needs a type", ex);
        }
    }

    private async Task WriteAsync()
    {
        try
        {
            await foreach (var message in _outbound.Reader.ReadAllAsync(_closing.Token))
            {
                await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, ApiJson.Options),
                    WebSocketMessageType.Text, true, CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            // Closing, or already gone.
        }

        try
        {
            await socket.CloseOutputAsync(_close.Status, _close.Reason, CancellationToken.None);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            socket.Abort();
        }
    }
}
