namespace Circus.Api.Contracts;

public sealed record InstrumentView(string Symbol, decimal TickSize, ApiMatchingAlgorithm MatchingAlgorithm);

public sealed record OrderView(
    string Symbol,
    string ClientOrderId,
    string ExchangeOrderId,
    ApiSide Side,
    ApiOrderType Type,
    ApiTimeInForce TimeInForce,
    DateOnly? ExpireDate,
    ApiOrderStatus Status,
    int Quantity,
    int FilledQuantity,
    int RemainingQuantity,
    int? MaxVisibleQuantity,
    decimal? Price,
    decimal? TriggerPrice,
    DateTime CreatedTime,
    DateTime ModifiedTime);
