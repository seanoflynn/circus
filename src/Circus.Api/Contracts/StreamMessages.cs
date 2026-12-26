using System.Text.Json.Serialization;

namespace Circus.Api.Contracts;

public enum StreamChannel
{
    // Depth, trades, status and indicative prices for one instrument.
    MarketData,

    // Your own orders and fills, in every instrument.
    Orders
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Authenticate), "authenticate")]
[JsonDerivedType(typeof(Subscribe), "subscribe")]
[JsonDerivedType(typeof(Unsubscribe), "unsubscribe")]
public abstract record ClientMessage;

public sealed record Authenticate(string ApiKey) : ClientMessage;

public sealed record Subscribe(StreamChannel Channel, string? Symbol = null) : ClientMessage;

public sealed record Unsubscribe(StreamChannel Channel, string? Symbol = null) : ClientMessage;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Authenticated), "authenticated")]
[JsonDerivedType(typeof(MarketSnapshot), "marketSnapshot")]
[JsonDerivedType(typeof(MarketMessage), "marketUpdate")]
[JsonDerivedType(typeof(OrdersSnapshot), "ordersSnapshot")]
[JsonDerivedType(typeof(OrdersMessage), "ordersUpdate")]
[JsonDerivedType(typeof(Unsubscribed), "unsubscribed")]
[JsonDerivedType(typeof(StreamError), "error")]
public abstract record ServerMessage;

public sealed record Authenticated(string CompanyId) : ServerMessage;

// A snapshot is the state as of its sequence. The next update carries the next number, and a number
// that is not the last one plus one means something was missed.
public sealed record MarketSnapshot(string Symbol, long Sequence, IReadOnlyList<PriceLevel> Bids,
    IReadOnlyList<PriceLevel> Offers, MarketStatusChanged? Status, IndicativePrice? Indicative,
    Traded? LastTrade) : ServerMessage;

public sealed record MarketMessage(string Symbol, long Sequence, MarketUpdate Update) : ServerMessage;

public sealed record OrdersSnapshot(long Sequence, IReadOnlyList<OrderView> Orders) : ServerMessage;

public sealed record OrdersMessage(long Sequence, OrderUpdate Update) : ServerMessage;

public sealed record Unsubscribed(StreamChannel Channel, string? Symbol) : ServerMessage;

public sealed record StreamError(string Reason, string Message) : ServerMessage;
