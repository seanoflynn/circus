using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using NUnit.Framework;

namespace Circus.Tests.Api;

[TestFixture]
public class StreamTests
{
    private ApiServer _server;

    [SetUp]
    public async Task SetUp() => _server = await ApiServer.StartAsync();

    [TearDown]
    public async Task TearDown() => await _server.DisposeAsync();

    [Test]
    public async Task MarketData_StartsFromASnapshotAndCarriesOnFromIt()
    {
        await Place(ApiServer.Alice, "A1", "buy", 5, 100);

        await using var client = await StreamClient.ConnectAsync(_server, ApiServer.Bob);
        await client.SendAsync(new {type = "subscribe", channel = "marketData", symbol = "GOLD"});

        var snapshot = await client.ExpectAsync("marketSnapshot");
        Assert.AreEqual("""[{"price":100,"quantity":5,"orderCount":1}]""", snapshot["bids"].ToJsonString());
        Assert.AreEqual("open", snapshot["status"]["status"].GetValue<string>());
        var sequence = snapshot["sequence"].GetValue<long>();

        await Place(ApiServer.Bob, "B1", "sell", 5, 100);

        var updates = new List<JsonNode>();
        while (updates.All(u => u["update"]["type"].GetValue<string>() != "depth"))
            updates.Add(await client.ExpectAsync("marketUpdate"));

        Assert.AreEqual(Enumerable.Range(1, updates.Count).Select(i => sequence + i).ToList(),
            updates.Select(u => u["sequence"].GetValue<long>()).ToList());
        Assert.AreEqual(5, updates.Select(u => u["update"])
            .Single(u => u["type"].GetValue<string>() == "trade")["quantity"].GetValue<int>());
        Assert.AreEqual(0, updates.Last()["update"]["levels"][0]["quantity"].GetValue<int>());
    }

    [Test]
    public async Task Orders_ShowOnlyYourOwn()
    {
        await Place(ApiServer.Alice, "A1", "buy", 5, 100);

        await using var alice = await StreamClient.ConnectAsync(_server, ApiServer.Alice);
        await using var bob = await StreamClient.ConnectAsync(_server, ApiServer.Bob);
        await alice.SendAsync(new {type = "subscribe", channel = "orders"});
        await bob.SendAsync(new {type = "subscribe", channel = "orders"});

        var held = await alice.ExpectAsync("ordersSnapshot");
        Assert.AreEqual("A1", held["orders"].AsArray().Single()["clientOrderId"].GetValue<string>());
        Assert.IsEmpty((await bob.ExpectAsync("ordersSnapshot"))["orders"].AsArray());

        await Place(ApiServer.Bob, "B1", "sell", 2, 100);

        var filled = await alice.ExpectAsync("ordersUpdate");
        Assert.AreEqual(held["sequence"].GetValue<long>() + 1, filled["sequence"].GetValue<long>());
        Assert.AreEqual("filled", filled["update"]["type"].GetValue<string>());
        Assert.IsFalse(filled.ToJsonString().Contains("B1") || filled.ToJsonString().Contains("Bob"));

        Assert.AreEqual("accepted", (await bob.ExpectAsync("ordersUpdate"))["update"]["type"].GetValue<string>());
        var bobs = await bob.ExpectAsync("ordersUpdate");
        Assert.AreEqual("filled", bobs["update"]["type"].GetValue<string>());
        Assert.IsFalse(bobs.ToJsonString().Contains("A1") || bobs.ToJsonString().Contains("Alice"));
    }

    [Test]
    public async Task Unsubscribing_StopsTheUpdates_AndSubscribingAgainStartsAfresh()
    {
        await using var client = await StreamClient.ConnectAsync(_server, ApiServer.Alice);
        await client.SendAsync(new {type = "subscribe", channel = "orders"});
        await client.ExpectAsync("ordersSnapshot");
        await client.SendAsync(new {type = "unsubscribe", channel = "orders"});
        await client.ExpectAsync("unsubscribed");

        await Place(ApiServer.Alice, "A1", "buy", 5, 100);
        await client.SendAsync(new {type = "subscribe", channel = "orders"});

        Assert.AreEqual(1, (await client.ExpectAsync("ordersSnapshot"))["orders"].AsArray().Count);
    }

    [Test]
    public async Task AKey_MayComeAsTheFirstMessage()
    {
        await using var client = await StreamClient.ConnectAsync(_server);

        await client.SendTextAsync($$"""{"apiKey":"{{ApiServer.Alice}}","type":"authenticate"}""");

        Assert.AreEqual("Alice", (await client.ExpectAsync("authenticated"))["companyId"].GetValue<string>());
    }

    [TestCase("""{"type":"authenticate","apiKey":"wrong"}""")]
    [TestCase("""{"type":"subscribe","channel":"orders"}""")]
    [TestCase("nonsense")]
    public async Task AnythingElseFirst_IsClosedAndToldWhy(string first)
    {
        await using var client = await StreamClient.ConnectAsync(_server);

        await client.SendTextAsync(first);

        Assert.IsNull(await client.ReceiveAsync());
        Assert.AreEqual(WebSocketCloseStatus.PolicyViolation, client.CloseStatus);
        Assert.AreEqual("send a valid API key first", client.CloseReason);
    }

    [TestCase("nonsense", "invalidMessage")]
    [TestCase("{}", "invalidMessage")]
    [TestCase("""{"type":"dance"}""", "invalidMessage")]
    [TestCase("""{"type":"subscribe","channel":"marketData"}""", "invalidMessage")]
    [TestCase("""{"type":"subscribe","channel":"orders","symbol":"GOLD"}""", "invalidMessage")]
    [TestCase("""{"type":"subscribe","channel":"marketData","symbol":"TIN"}""", "unknownInstrument")]
    public async Task AMistake_IsAnsweredAndTheStreamStaysOpen(string mistake, string reason)
    {
        await using var client = await StreamClient.ConnectAsync(_server, ApiServer.Alice);

        await client.SendTextAsync(mistake);
        Assert.AreEqual(reason, (await client.ExpectAsync("error"))["reason"].GetValue<string>());

        await client.SendAsync(new {type = "subscribe", channel = "orders"});
        await client.ExpectAsync("ordersSnapshot");
    }

    [Test]
    public async Task AVenueThatStops_ClosesItsStreamsAndSaysSo()
    {
        await using var client = await StreamClient.ConnectAsync(_server, ApiServer.Alice);
        await using var other = await StreamClient.ConnectAsync(_server, ApiServer.OtherVenue);

        await _server.Venues.Venues.Single(v => v.Id == "main").Host.StopAsync();

        Assert.IsNull(await client.ReceiveAsync());
        Assert.AreEqual("the venue has stopped", client.CloseReason);

        await other.SendAsync(new {type = "subscribe", channel = "orders"});
        await other.ExpectAsync("ordersSnapshot");
    }

    [Test]
    public async Task AMessageThatIsTooLong_IsRefused()
    {
        await using var client = await StreamClient.ConnectAsync(_server, ApiServer.Alice);

        await client.SendTextAsync(new string('x', 10_000));

        Assert.IsNull(await client.ReceiveAsync());
        Assert.AreEqual(WebSocketCloseStatus.MessageTooBig, client.CloseStatus);
    }

    [Test]
    public async Task AnOrdinaryRequest_IsToldToUpgrade()
    {
        var response = await _server.Client(ApiServer.Alice).GetAsync("/v1/stream");

        Assert.AreEqual(HttpStatusCode.UpgradeRequired, response.StatusCode);
    }

    private async Task Place(string key, string id, string side, int quantity, decimal price)
    {
        using var client = _server.Client(key);
        var response = await client.PostAsJsonAsync("/v1/orders",
            new {symbol = "GOLD", clientOrderId = id, side, quantity, price});
        response.EnsureSuccessStatusCode();
    }
}
