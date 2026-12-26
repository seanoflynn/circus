using System.Text.Json;
using Circus.Actions;
using Circus.Api.Contracts;
using Circus.Events;
using Circus.MarketData;
using NUnit.Framework;

namespace Circus.Tests.Api;

// The wire format is what clients build against, so these spell it out. A failure here means a
// client would break, not that the expectation needs updating.
[TestFixture]
public class ContractTests
{
    private static readonly DateTime Now = new(2026, 1, 5, 9, 0, 0, DateTimeKind.Utc);
    private static readonly Instrument Gold = new("GCZ6", 0.5m);

    [Test]
    public void ALimitOrder_IsTheDefaultAndNeedsLittle()
    {
        var request = Parse("""{"symbol":"GCZ6","clientOrderId":"A1","side":"buy","quantity":3,"price":100.5}""");

        Assert.IsTrue(request.TryToAction("Me", out var action, out _));

        Assert.AreEqual(new CreateLimitOrder
        {
            Symbol = "GCZ6", CompanyId = "Me", ClientOrderId = "A1", Side = Side.Buy, Quantity = 3, Price = 100.5m,
            OrderValidity = new OrderValidity.Day()
        }, action);
    }

    [TestCase("limit", "\"price\":1", typeof(CreateLimitOrder))]
    [TestCase("market", "\"minQuantity\":null", typeof(CreateMarketOrder))]
    [TestCase("marketLimit", "\"minQuantity\":null", typeof(CreateMarketLimitOrder))]
    [TestCase("stopLimit", "\"price\":1,\"triggerPrice\":1", typeof(CreateStopLimitOrder))]
    [TestCase("stopMarket", "\"triggerPrice\":1", typeof(CreateStopMarketOrder))]
    public void EveryOrderType_HasAnAction(string type, string prices, Type expected)
    {
        var request = Parse("{\"symbol\":\"X\",\"clientOrderId\":\"A\",\"side\":\"sell\",\"type\":\"" + type +
                            "\",\"quantity\":1,\"maxVisibleQuantity\":1," + prices + "}");

        Assert.IsTrue(request.TryToAction("Me", out var action, out _));
        Assert.AreEqual(expected, action.GetType());
        Assert.AreEqual(1, action.MaxVisibleQuantity);
    }

    [TestCase("\"type\":\"limit\"")]
    [TestCase("\"type\":\"market\",\"price\":1")]
    [TestCase("\"type\":\"stopMarket\"")]
    [TestCase("\"price\":1,\"triggerPrice\":1")]
    [TestCase("\"price\":1,\"timeInForce\":\"goodTilDate\"")]
    [TestCase("\"price\":1,\"expireDate\":\"2026-01-06\"")]
    [TestCase("\"price\":1,\"minQuantity\":1")]
    public void ARequestThatContradictsItself_SaysWhy(string fields)
    {
        var request = Parse("""{"symbol":"X","clientOrderId":"A","side":"buy","quantity":1,""" + fields + "}");

        Assert.IsFalse(request.TryToAction("Me", out var action, out var error));
        Assert.IsNull(action);
        Assert.IsNotEmpty(error);
    }

    [TestCase("\"companyId\":\"SomeoneElse\"")]
    [TestCase("\"timeinforceTypo\":\"day\"")]
    public void AFieldThatDoesNotExist_Refused(string field)
    {
        Assert.Throws<JsonException>(() =>
            Parse("""{"symbol":"X","clientOrderId":"A","side":"buy","quantity":1,"price":1,""" + field + "}"));
    }

    [Test]
    public void AFill_OnTheWire()
    {
        var order = new Order("Me", "77", "A1", Gold, Now, Now, null, OrderStatus.Working, OrderType.Limit,
            new OrderValidity.Day(), Side.Buy, 5, 2, 3, 3, 100.5m, null);

        Assert.AreEqual(
            """{"type":"filled","tradeId":"9","price":100.5,"quantity":2,"isResting":true,"order":{"symbol":"GCZ6","clientOrderId":"A1","exchangeOrderId":"77","side":"buy","type":"limit","timeInForce":"day","status":"working","quantity":5,"filledQuantity":2,"remainingQuantity":3,"price":100.5,"createdTime":"2026-01-05T09:00:00Z","modifiedTime":"2026-01-05T09:00:00Z"},"time":"2026-01-05T09:00:00Z"}""",
            Json(new FillOrderConfirmed("GCZ6", Now, "Me", order, "9", 100.5m, 2, 5, true).ToUpdate()));
    }

    [Test]
    public void Depth_OnTheWire_SaysARemovedLevelIsNowEmpty()
    {
        var data = new MarketByPriceDeltaEvent("GCZ6", Now, 10, new[]
        {
            new MarketByPriceDelta(Side.Buy, 0, 100m, 5, 2, LevelChangeAction.Added),
            new MarketByPriceDelta(Side.Sell, 0, 101m, 7, 1, LevelChangeAction.Removed)
        });

        Assert.AreEqual(
            """{"type":"depth","levels":[{"side":"buy","price":100,"quantity":5,"orderCount":2},{"side":"sell","price":101,"quantity":0,"orderCount":0}],"time":"2026-01-05T09:00:00Z"}""",
            Json(data.ToUpdate()));
    }

    [Test]
    public void OrderByOrderData_HasNoContractYet()
    {
        Assert.IsNull(new MarketByOrderDeltaEvent("GCZ6", Now, Array.Empty<MarketByOrderDelta>()).ToUpdate());
    }

    // Engine names reach the wire as reasons, so renaming one breaks clients. Adding one is fine.
    [Test]
    public void RejectReasons_KeepTheirNames()
    {
        var names = Enum.GetValues<OrderRejectedReason>()
            .Select(r => ((OrderRejected) new CreateOrderRejected("X", Now, "Me", "A", r).ToUpdate()).Reason);

        Assert.AreEqual(new[]
        {
            "marketClosed", "marketOrdersNotAccepted", "invalidQuantity", "invalidPriceIncrement", "orderNotInBook",
            "orderInBook", "orderIdAlreadyUsed", "tooLateToCancel", "noOrdersToMatchMarketOrder",
            "noLastTradedPrice", "triggerPriceMustBeLessThanLastTradedPrice",
            "triggerPriceMustBeGreaterThanLastTradedPrice", "triggerPriceMustBeLessThanPrice",
            "triggerPriceMustBeGreaterThanPrice", "noChange", "invalidExpireDate", "clientOrderIdRequired",
            "clientOrderIdTooLong", "companyIdRequired", "companyIdTooLong", "selfMatchPreventionIdTooLong",
            "priceOutsideBands", "minQuantityOutOfRange", "insufficientLiquidityForMinQuantity",
            "maxVisibleQuantityOutOfRange", "triggerPriceTooFarFromPrice", "beyondDailyPriceLimit"
        }, names.ToArray());
    }

    private static PlaceOrderRequest Parse(string json) =>
        JsonSerializer.Deserialize<PlaceOrderRequest>(json, ApiJson.Options);

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, ApiJson.Options);
}
