using Circus.Actions;
using Circus.Events;
using Circus.MarketData;

namespace Circus.Api.Contracts;

// The one place engine types and wire types meet, so either can change without the other.
public static class ContractMapping
{
    public static bool TryToAction(this PlaceOrderRequest request, string companyId, out CreateOrder? action,
        out string? error)
    {
        action = null;
        error = Problem(request);
        if (error != null) return false;

        var validity = ToValidity(request);
        var side = request.Side == ApiSide.Buy ? Side.Buy : Side.Sell;

        action = request.Type switch
        {
            ApiOrderType.Limit => new CreateLimitOrder
            {
                Symbol = request.Symbol, CompanyId = companyId, ClientOrderId = request.ClientOrderId,
                OrderValidity = validity, Side = side, Quantity = request.Quantity, Price = request.Price!.Value
            },
            ApiOrderType.Market => new CreateMarketOrder
            {
                Symbol = request.Symbol, CompanyId = companyId, ClientOrderId = request.ClientOrderId,
                OrderValidity = validity, Side = side, Quantity = request.Quantity
            },
            ApiOrderType.MarketLimit => new CreateMarketLimitOrder
            {
                Symbol = request.Symbol, CompanyId = companyId, ClientOrderId = request.ClientOrderId,
                OrderValidity = validity, Side = side, Quantity = request.Quantity
            },
            ApiOrderType.StopLimit => new CreateStopLimitOrder
            {
                Symbol = request.Symbol, CompanyId = companyId, ClientOrderId = request.ClientOrderId,
                OrderValidity = validity, Side = side, Quantity = request.Quantity, Price = request.Price!.Value,
                TriggerPrice = request.TriggerPrice!.Value
            },
            ApiOrderType.StopMarket => new CreateStopMarketOrder
            {
                Symbol = request.Symbol, CompanyId = companyId, ClientOrderId = request.ClientOrderId,
                OrderValidity = validity, Side = side, Quantity = request.Quantity,
                TriggerPrice = request.TriggerPrice!.Value
            },
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Type, "unknown order type")
        };

        action = action with {MaxVisibleQuantity = request.MaxVisibleQuantity};
        return true;
    }

    public static UpdateOrder ToAction(this AmendOrderRequest request, string companyId, string symbol,
        string clientOrderId) =>
        new()
        {
            Symbol = symbol, CompanyId = companyId, ClientOrderId = request.NewClientOrderId,
            PreviousClientOrderId = clientOrderId, NewTotalQuantity = request.Quantity, Price = request.Price,
            TriggerPrice = request.TriggerPrice
        };

    // Only what the request says about itself. Whether the venue takes it is for the venue to say.
    private static string? Problem(PlaceOrderRequest request)
    {
        var needsPrice = request.Type is ApiOrderType.Limit or ApiOrderType.StopLimit;
        var needsTrigger = request.Type is ApiOrderType.StopLimit or ApiOrderType.StopMarket;
        var type = ApiJson.Name(request.Type);

        if (needsPrice && request.Price == null) return $"a {type} order needs a price";
        if (!needsPrice && request.Price != null) return $"a {type} order takes no price";
        if (needsTrigger && request.TriggerPrice == null) return $"a {type} order needs a triggerPrice";
        if (!needsTrigger && request.TriggerPrice != null) return $"a {type} order takes no triggerPrice";

        if (request.TimeInForce == ApiTimeInForce.GoodTilDate != (request.ExpireDate != null))
            return "expireDate goes with a timeInForce of goodTilDate, and only with that";
        if (request.MinQuantity != null && request.TimeInForce != ApiTimeInForce.ImmediateOrCancel)
            return "minQuantity needs a timeInForce of immediateOrCancel";

        return null;
    }

    private static OrderValidity ToValidity(PlaceOrderRequest request) => request.TimeInForce switch
    {
        ApiTimeInForce.Day => new OrderValidity.Day(),
        ApiTimeInForce.GoodTilCancelled => new OrderValidity.GoodTilCanceled(),
        ApiTimeInForce.GoodTilDate => new OrderValidity.GoodTilDate {Date = request.ExpireDate!.Value},
        ApiTimeInForce.ImmediateOrCancel => new OrderValidity.ImmediateOrCancel {MinQuantity = request.MinQuantity},
        _ => throw new ArgumentOutOfRangeException(nameof(request), request.TimeInForce, "unknown time in force")
    };

    public static InstrumentView ToView(this Instrument instrument) =>
        new(instrument.Symbol, instrument.TickSize, instrument.MatchingAlgorithm switch
        {
            MatchingAlgorithm.PriceTime => ApiMatchingAlgorithm.PriceTime,
            MatchingAlgorithm.ProRata => ApiMatchingAlgorithm.ProRata,
            var other => throw new ArgumentOutOfRangeException(nameof(instrument), other, "unknown algorithm")
        });

    public static OrderView ToView(this Order order) =>
        new(order.Instrument.Symbol, order.ClientOrderId, order.ExchangeOrderId, ToApi(order.Side),
            order.Type switch
            {
                OrderType.Limit => ApiOrderType.Limit,
                OrderType.Market => ApiOrderType.Market,
                OrderType.MarketLimit => ApiOrderType.MarketLimit,
                OrderType.StopLimit => ApiOrderType.StopLimit,
                OrderType.StopMarket => ApiOrderType.StopMarket,
                _ => throw new ArgumentOutOfRangeException(nameof(order), order.Type, "unknown order type")
            },
            order.OrderValidity switch
            {
                OrderValidity.Day => ApiTimeInForce.Day,
                OrderValidity.GoodTilCanceled => ApiTimeInForce.GoodTilCancelled,
                OrderValidity.GoodTilDate => ApiTimeInForce.GoodTilDate,
                OrderValidity.ImmediateOrCancel => ApiTimeInForce.ImmediateOrCancel,
                _ => throw new ArgumentOutOfRangeException(nameof(order), order.OrderValidity, "unknown validity")
            },
            (order.OrderValidity as OrderValidity.GoodTilDate)?.Date,
            order.Status switch
            {
                OrderStatus.Hidden => ApiOrderStatus.Pending,
                OrderStatus.Working => ApiOrderStatus.Working,
                OrderStatus.Filled => ApiOrderStatus.Filled,
                OrderStatus.Cancelled => ApiOrderStatus.Cancelled,
                OrderStatus.Expired => ApiOrderStatus.Expired,
                _ => throw new ArgumentOutOfRangeException(nameof(order), order.Status, "unknown status")
            },
            order.Quantity, order.FilledQuantity, order.RemainingQuantity, order.MaxVisibleQuantity, order.Price,
            order.TriggerPrice, order.CreatedTime, order.ModifiedTime);

    public static OrderUpdate ToUpdate(this OrderEvent ev) => ev switch
    {
        CreateOrderConfirmed e => new OrderAccepted(e.Time, e.Order.ToView()),
        UpdateOrderConfirmed e => new OrderAmended(e.Time, e.PreviousClientOrderId, e.Order.ToView()),
        FillOrderConfirmed e => new OrderFilled(e.Time, e.TradeId, e.Price, e.Quantity, e.IsResting,
            e.Order.ToView()),
        CancelOrderConfirmed e => new OrderCancelled(e.Time, e.PreviousClientOrderId, ApiJson.Name(e.Reason),
            e.Order.ToView()),
        ExpireOrderConfirmed e => new OrderExpired(e.Time, e.Order.ToView()),
        CreateOrderRejected e => new OrderRejected(e.Time, e.Symbol, e.ClientOrderId, null, ApiJson.Name(e.Reason)),
        UpdateOrderRejected e => new OrderRejected(e.Time, e.Symbol, e.ClientOrderId, e.PreviousClientOrderId,
            ApiJson.Name(e.Reason)),
        CancelOrderRejected e => new OrderRejected(e.Time, e.Symbol, e.ClientOrderId, e.PreviousClientOrderId,
            ApiJson.Name(e.Reason)),
        _ => throw new ArgumentException($"no contract for {ev.GetType().Name}", nameof(ev))
    };

    // Null for the order-by-order and snapshot messages, which this API does not carry.
    public static MarketUpdate? ToUpdate(this MarketDataEvent data) => data switch
    {
        MarketByPriceDeltaEvent e => new DepthChanged(e.Time, e.Changes.Select(c => new LevelUpdate(ToApi(c.Side),
            c.Price, c.Action == LevelChangeAction.Removed ? 0 : c.Quantity,
            c.Action == LevelChangeAction.Removed ? 0 : c.Count)).ToList()),
        TradeDataEvent e => new Traded(e.Time, e.TradeId, e.Price, e.Quantity),
        InstrumentStatusDataEvent e => new MarketStatusChanged(e.Time, ToApi(e.Status), ApiJson.Name(e.Reason),
            e.ResumesAt, e.LimitState is { } side ? ToApi(side) : null),
        IndicativePriceDataEvent e => new IndicativePrice(e.Time, e.Price, e.Quantity),
        _ => null
    };

    public static PriceLevel ToView(this Level level) => new(level.Price, level.Quantity, level.Count);

    private static ApiSide ToApi(Side side) => side == Side.Buy ? ApiSide.Buy : ApiSide.Sell;

    private static ApiMarketStatus ToApi(OrderBookStatus status) => status switch
    {
        OrderBookStatus.Closed => ApiMarketStatus.Closed,
        OrderBookStatus.PreOpen => ApiMarketStatus.PreOpen,
        OrderBookStatus.Open => ApiMarketStatus.Open,
        OrderBookStatus.Paused => ApiMarketStatus.Paused,
        OrderBookStatus.Halted => ApiMarketStatus.Halted,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "unknown status")
    };
}
