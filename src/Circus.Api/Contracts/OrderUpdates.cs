using System.Text.Json.Serialization;

namespace Circus.Api.Contracts;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(OrderAccepted), "accepted")]
[JsonDerivedType(typeof(OrderAmended), "amended")]
[JsonDerivedType(typeof(OrderFilled), "filled")]
[JsonDerivedType(typeof(OrderCancelled), "cancelled")]
[JsonDerivedType(typeof(OrderExpired), "expired")]
[JsonDerivedType(typeof(OrderRejected), "rejected")]
public abstract record OrderUpdate(DateTime Time);

public sealed record OrderAccepted(DateTime Time, OrderView Order) : OrderUpdate(Time);

public sealed record OrderAmended(DateTime Time, string PreviousClientOrderId, OrderView Order) : OrderUpdate(Time);

public sealed record OrderFilled(DateTime Time, string TradeId, decimal Price, int Quantity, bool IsResting,
    OrderView Order) : OrderUpdate(Time);

public sealed record OrderCancelled(DateTime Time, string PreviousClientOrderId, string Reason, OrderView Order)
    : OrderUpdate(Time);

public sealed record OrderExpired(DateTime Time, OrderView Order) : OrderUpdate(Time);

public sealed record OrderRejected(DateTime Time, string Symbol, string ClientOrderId,
    string? PreviousClientOrderId, string Reason) : OrderUpdate(Time);
