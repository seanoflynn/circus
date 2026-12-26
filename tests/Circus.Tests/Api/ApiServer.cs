using System.Net.Http.Headers;
using Circus.Api;
using Circus.Api.Security;
using Circus.Api.Venues;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Circus.Tests.Api;

// The real server on a real port, configured by the test. The market opened hours ago and closes
// hours from now, whatever time the test runs at.
internal sealed class ApiServer : IAsyncDisposable
{
    public const string Alice = "alice-key";
    public const string Bob = "bob-key";
    public const string OtherVenue = "other-venue-key";

    private readonly WebApplication _app;

    private ApiServer(WebApplication app)
    {
        _app = app;
        Address = new Uri(app.Urls.Single());
    }

    public Uri Address { get; }

    public VenueDirectory Venues => _app.Services.GetRequiredService<VenueDirectory>();

    public T Service<T>() => _app.Services.GetRequiredService<T>();

    public static async Task<ApiServer> StartAsync(params (string Key, string Value)[] settings)
    {
        var preOpen = TimeSpan.FromHours((DateTime.UtcNow.Hour + 18) % 24);
        var config = new Dictionary<string, string>();

        foreach (var venue in new[] {"main", "other"})
        {
            config[$"Venues:{venue}:Instruments:0:Symbol"] = "GOLD";
            config[$"Venues:{venue}:Instruments:0:TickSize"] = "10";
            config[$"Venues:{venue}:Instruments:1:Symbol"] = "SILVER";
            config[$"Venues:{venue}:Schedule:PreOpen"] = preOpen.ToString("c");
            config[$"Venues:{venue}:Schedule:Open"] = (preOpen + TimeSpan.FromMinutes(1)).ToString("c");
            config[$"Venues:{venue}:Schedule:Close"] = (preOpen + TimeSpan.FromHours(23)).ToString("c");
        }

        Participant("main", 0, "Alice", Alice);
        Participant("main", 1, "Bob", Bob);
        Participant("other", 0, "Alice", OtherVenue);

        foreach (var (key, value) in settings)
            config[key] = value;

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions {EnvironmentName = "Test"});
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(config);
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = CircusApi.Build(builder);
        await app.StartAsync();
        return new ApiServer(app);

        void Participant(string venue, int index, string company, string key)
        {
            config[$"Venues:{venue}:Participants:{index}:CompanyId"] = company;
            config[$"Venues:{venue}:Participants:{index}:ApiKeyHash"] = ApiKeys.Hash(key);
        }
    }

    public HttpClient Client(string key = null)
    {
        var client = new HttpClient {BaseAddress = Address, Timeout = TimeSpan.FromSeconds(10)};
        if (key != null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
