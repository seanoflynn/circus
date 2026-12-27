namespace Circus;

public record Order(
    string CompanyId,
    string ExchangeOrderId,
    string ClientOrderId,
    Instrument Instrument,
    DateTime CreatedTime,
    DateTime ModifiedTime,
    DateTime? CompletedTime,
    OrderStatus Status,
    OrderType Type,
    OrderValidity OrderValidity,
    Side Side,
    int Quantity,
    int FilledQuantity,
    int RemainingQuantity,
    int DisplayedQuantity,
    decimal? Price,
    decimal? TriggerPrice,
    string? SelfMatchPreventionId = null,
    SelfMatchPreventionInstruction? SelfMatchPreventionInstruction = null,
    int? MaxVisibleQuantity = null,

    string? CorrelationId = null
);
