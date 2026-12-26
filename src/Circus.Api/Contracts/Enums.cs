namespace Circus.Api.Contracts;

public enum ApiSide
{
    Buy,
    Sell
}

public enum ApiOrderType
{
    Limit,
    Market,
    MarketLimit,
    StopLimit,
    StopMarket
}

public enum ApiTimeInForce
{
    Day,
    GoodTilCancelled,
    GoodTilDate,
    ImmediateOrCancel
}

public enum ApiOrderStatus
{
    // A stop waiting for its trigger.
    Pending,
    Working,
    Filled,
    Cancelled,
    Expired
}

public enum ApiMarketStatus
{
    Closed,
    PreOpen,
    Open,
    Paused,
    Halted
}

public enum ApiMatchingAlgorithm
{
    PriceTime,
    ProRata
}
