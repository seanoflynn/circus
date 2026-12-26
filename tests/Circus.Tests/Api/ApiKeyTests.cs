using System.Net;
using NUnit.Framework;

namespace Circus.Tests.Api;

[TestFixture]
public class ApiKeyTests
{
    [Test]
    public async Task AKnownKey_IsLetIn()
    {
        await using var server = await ApiServer.StartAsync();

        var body = await server.Client(ApiServer.Alice).GetStringAsync("/v1/instruments");

        Assert.AreEqual(
            """[{"symbol":"GOLD","tickSize":10,"matchingAlgorithm":"priceTime"},{"symbol":"SILVER","tickSize":1,"matchingAlgorithm":"priceTime"}]""",
            body);
    }

    [TestCase(null)]
    [TestCase("wrong")]
    [TestCase("")]
    public async Task AnythingElse_IsNot(string key)
    {
        await using var server = await ApiServer.StartAsync();
        using var client = server.Client();
        if (key != null) client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", $"Bearer {key}");

        var response = await client.GetAsync("/v1/instruments");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual("Bearer", response.Headers.WwwAuthenticate.ToString());
    }

    [Test]
    public async Task TheHashOfAKey_IsNotAKey()
    {
        await using var server = await ApiServer.StartAsync();

        var response = await server.Client(Circus.Api.Security.ApiKeys.Hash(ApiServer.Alice))
            .GetAsync("/v1/instruments");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Test]
    public async Task Health_NeedsNoKey()
    {
        await using var server = await ApiServer.StartAsync();

        Assert.AreEqual("ok", await server.Client().GetStringAsync("/healthz"));
    }

    [Test]
    public async Task Health_SaysWhenAVenueHasStopped()
    {
        await using var server = await ApiServer.StartAsync();
        await server.Venues.Venues.First().Host.StopAsync();

        var response = await server.Client().GetAsync("/healthz");

        Assert.AreEqual(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [TestCase("Venues:main:Participants:1:CompanyId", "Bot7")]
    [TestCase("Venues:main:Participants:1:CompanyId", "")]
    [TestCase("Venues:main:Participants:1:ApiKeyHash", "not-a-hash")]
    [TestCase("Venues:main:Instruments:0:TickSize", "0")]
    [TestCase("Venues:main:Instruments:0:Symbol", "")]
    public void AConfigurationThatCannotWork_StopsTheServerStarting(string key, string value)
    {
        Assert.CatchAsync<ArgumentException>(() => ApiServer.StartAsync((key, value)));
    }

    [Test]
    public void TwoCompaniesSharingAKey_Refused()
    {
        Assert.CatchAsync<ArgumentException>(() => ApiServer.StartAsync(
            ("Venues:main:Participants:1:ApiKeyHash", Circus.Api.Security.ApiKeys.Hash(ApiServer.Alice))));
    }
}
