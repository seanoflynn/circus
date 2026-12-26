namespace Circus.Api.Contracts;

public sealed record PlaceOrderRequest
{
    public required string Symbol { get; init; }

    // Unique per company and instrument for the trading day.
    public required string ClientOrderId { get; init; }

    public required ApiSide Side { get; init; }

    public required int Quantity { get; init; }

    public ApiOrderType Type { get; init; } = ApiOrderType.Limit;

    public decimal? Price { get; init; }

    public decimal? TriggerPrice { get; init; }

    public ApiTimeInForce TimeInForce { get; init; } = ApiTimeInForce.Day;

    // For GoodTilDate only.
    public DateOnly? ExpireDate { get; init; }

    // For ImmediateOrCancel only. Equal to Quantity makes the order fill-or-kill.
    public int? MinQuantity { get; init; }

    public int? MaxVisibleQuantity { get; init; }
}

public sealed record AmendOrderRequest
{
    // An amended order is known by this id from then on.
    public required string NewClientOrderId { get; init; }

    // The new total, including anything already filled.
    public int? Quantity { get; init; }

    public decimal? Price { get; init; }

    public decimal? TriggerPrice { get; init; }
}
