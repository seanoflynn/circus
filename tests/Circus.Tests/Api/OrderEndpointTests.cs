using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Circus.Api.Contracts;
using NUnit.Framework;

namespace Circus.Tests.Api;

[TestFixture]
public class OrderEndpointTests
{
    private ApiServer _server;
    private HttpClient _alice;
    private HttpClient _bob;

    [SetUp]
    public async Task SetUp()
    {
        _server = await ApiServer.StartAsync();
        _alice = _server.Client(ApiServer.Alice);
        _bob = _server.Client(ApiServer.Bob);
    }

    [TearDown]
    public async Task TearDown()
    {
        _alice.Dispose();
        _bob.Dispose();
        await _server.DisposeAsync();
    }

    [Test]
    public async Task Place_Amend_Cancel()
    {
        var placed = await Order(await Place(_alice, "A1", "buy", 5, 100), HttpStatusCode.Created);
        Assert.AreEqual(ApiOrderStatus.Working, placed.Status);
        Assert.AreEqual(100, placed.Price);

        var amended = await Order(await _alice.PatchAsJsonAsync("/v1/orders/GOLD/A1",
            new {newClientOrderId = "A2", price = 110, quantity = 7}), HttpStatusCode.OK);
        Assert.AreEqual("A2", amended.ClientOrderId);
        Assert.AreEqual(110, amended.Price);
        Assert.AreEqual(7, amended.Quantity);
        Assert.AreEqual("A2", (await Open(_alice)).Single().ClientOrderId);

        var cancelled = await Order(await _alice.DeleteAsync("/v1/orders/GOLD/A2"), HttpStatusCode.OK);
        Assert.AreEqual(ApiOrderStatus.Cancelled, cancelled.Status);
        Assert.IsEmpty(await Open(_alice));
    }

    [Test]
    public async Task AnOrderThatTradesOnArrival_ComesBackFilled()
    {
        await Place(_alice, "A1", "buy", 5, 100);

        var filled = await Order(await Place(_bob, "B1", "sell", 3, 100), HttpStatusCode.Created);

        Assert.AreEqual(ApiOrderStatus.Filled, filled.Status);
        Assert.AreEqual(3, filled.FilledQuantity);

        var resting = (await Open(_alice)).Single();
        Assert.AreEqual(3, resting.FilledQuantity);
        Assert.AreEqual(2, resting.RemainingQuantity);
        Assert.IsEmpty(await Open(_bob));
    }

    [Test]
    public async Task AnImmediateOrderWithNothingToMeet_ComesBackCancelled()
    {
        var response = await _alice.PostAsJsonAsync("/v1/orders", new
        {
            symbol = "GOLD", clientOrderId = "A1", side = "buy", quantity = 1, price = 100,
            timeInForce = "immediateOrCancel"
        });

        Assert.AreEqual(ApiOrderStatus.Cancelled, (await Order(response, HttpStatusCode.Created)).Status);
    }

    [Test]
    public async Task TheSameIdInTwoInstruments_IsTwoOrders()
    {
        await Order(await Place(_alice, "A1", "buy", 1, 100), HttpStatusCode.Created);
        await Order(await Place(_alice, "A1", "buy", 1, 100, "SILVER"), HttpStatusCode.Created);

        await _alice.DeleteAsync("/v1/orders/SILVER/A1");

        Assert.AreEqual("GOLD", (await Open(_alice)).Single().Symbol);
        Assert.IsEmpty(await _alice.GetFromJsonAsync<List<OrderView>>("/v1/orders?symbol=SILVER", ApiJson.Options));
    }

    [Test]
    public async Task AnotherCompanysOrder_CannotBeSeenOrTouched()
    {
        await Place(_alice, "A1", "buy", 5, 100);

        Assert.IsEmpty(await Open(_bob));
        await Refused(await _bob.DeleteAsync("/v1/orders/GOLD/A1"), HttpStatusCode.NotFound, "orderNotInBook");
        await Refused(await _bob.PatchAsJsonAsync("/v1/orders/GOLD/A1", new {newClientOrderId = "B1", price = 90}),
            HttpStatusCode.NotFound, "orderNotInBook");
        Assert.AreEqual(1, (await Open(_alice)).Count);
    }

    [Test]
    public async Task ACompanyOfTheSameNameInAnotherVenue_IsSomebodyElse()
    {
        await Place(_alice, "A1", "buy", 5, 100);

        Assert.IsEmpty(await Open(_server.Client(ApiServer.OtherVenue)));
    }

    [Test]
    public async Task WhatTheVenueRejects_SaysWhy()
    {
        await Refused(await Place(_alice, "A1", "buy", 5, 105), HttpStatusCode.UnprocessableEntity,
            "invalidPriceIncrement");
        await Refused(await Place(_alice, "A1", "buy", 0, 100), HttpStatusCode.UnprocessableEntity,
            "invalidQuantity");
        await Refused(await Place(_alice, new string('x', 65), "buy", 1, 100), HttpStatusCode.UnprocessableEntity,
            "clientOrderIdTooLong");

        await Place(_alice, "A1", "buy", 5, 100);
        await Refused(await Place(_alice, "A1", "buy", 5, 100), HttpStatusCode.Conflict, "orderInBook");
        await _alice.DeleteAsync("/v1/orders/GOLD/A1?cancelId=C1");
        await Refused(await Place(_alice, "A1", "buy", 5, 100), HttpStatusCode.Conflict, "orderIdAlreadyUsed");
        await Refused(await _alice.DeleteAsync("/v1/orders/GOLD/C1"), HttpStatusCode.Conflict, "tooLateToCancel");
    }

    [Test]
    public async Task WhatNeverReachesTheVenue_SaysWhy()
    {
        await Refused(await Place(_alice, "A1", "buy", 1, 100, "TIN"), HttpStatusCode.NotFound,
            "unknownInstrument");
        await Refused(await _alice.PostAsJsonAsync("/v1/orders",
                new {symbol = "GOLD", clientOrderId = "A1", side = "buy", quantity = 1}), HttpStatusCode.BadRequest,
            "invalidRequest");

        var unknownField = await _alice.PostAsJsonAsync("/v1/orders",
            new {symbol = "GOLD", clientOrderId = "A1", side = "buy", quantity = 1, price = 100, companyId = "Bob"});
        Assert.AreEqual(HttpStatusCode.BadRequest, unknownField.StatusCode);

        var nullSymbol = await _alice.PostAsJsonAsync("/v1/orders",
            new {symbol = (string) null, clientOrderId = "A1", side = "buy", quantity = 1, price = 100});
        Assert.AreEqual(HttpStatusCode.BadRequest, nullSymbol.StatusCode);
        Assert.IsEmpty(await Open(_alice));
        Assert.IsEmpty(await Open(_bob));
    }

    [Test]
    public async Task AStoppedVenue_SaysSo_AndTheOtherCarriesOn()
    {
        await _server.Venues.Venues.Single(v => v.Id == "main").Host.StopAsync();

        await Refused(await Place(_alice, "A1", "buy", 1, 100), HttpStatusCode.ServiceUnavailable, "venueStopped");
        await Order(await Place(_server.Client(ApiServer.OtherVenue), "A1", "buy", 1, 100), HttpStatusCode.Created);
    }

    [Test]
    public async Task ManyOrdersAtOnce_AreEachAnsweredWithTheirOwn()
    {
        var responses = await Task.WhenAll(Enumerable.Range(1, 200).Select(async i =>
            (Id: $"A{i}", Order: await Order(await Place(_alice, $"A{i}", "buy", i, 100), HttpStatusCode.Created))));

        foreach (var (id, order) in responses)
            Assert.AreEqual(id, $"A{order.Quantity}");

        Assert.AreEqual(200, (await Open(_alice)).Count);
        Assert.AreEqual(200, responses.Select(r => r.Order.ExchangeOrderId).Distinct().Count());
    }

    private static Task<HttpResponseMessage> Place(HttpClient client, string id, string side, int quantity,
        decimal price, string symbol = "GOLD") =>
        client.PostAsJsonAsync("/v1/orders", new {symbol, clientOrderId = id, side, quantity, price});

    private static Task<List<OrderView>> Open(HttpClient client) =>
        client.GetFromJsonAsync<List<OrderView>>("/v1/orders", ApiJson.Options);

    private static async Task<OrderView> Order(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.AreEqual(expected, response.StatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<OrderView>(ApiJson.Options);
    }

    private static async Task Refused(HttpResponseMessage response, HttpStatusCode status, string reason)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.AreEqual(status, response.StatusCode, body);
        Assert.AreEqual(reason, JsonDocument.Parse(body).RootElement.GetProperty("reason").GetString());
    }
}
