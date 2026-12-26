using Circus.Api.Contracts;
using Circus.Api.Orders;
using Circus.Api.Security;
using Circus.Api.Streaming;
using Circus.Api.Venues;
using Microsoft.AspNetCore.Authentication;

namespace Circus.Api;

public static class CircusApi
{
    public static WebApplication Build(WebApplicationBuilder builder)
    {
        builder.Services.Configure<Dictionary<string, VenueOptions>>(builder.Configuration.GetSection("Venues"));
        builder.Services.Configure<StreamOptions>(builder.Configuration.GetSection("Stream"));
        builder.Services.AddSingleton<VenueDirectory>();
        builder.Services.AddHostedService(services => services.GetRequiredService<VenueDirectory>());

        builder.Services.AddAuthentication(ApiKeyAuthentication.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthentication>(ApiKeyAuthentication.SchemeName, null);
        builder.Services.AddAuthorization();

        builder.Services.ConfigureHttpJsonOptions(options => ApiJson.Configure(options.SerializerOptions));
        builder.Services.AddProblemDetails();

        var app = builder.Build();

        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(15), KeepAliveTimeout = TimeSpan.FromSeconds(15)
        });
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapGet("/healthz", Health);

        var v1 = app.MapGroup("/v1").RequireAuthorization();
        v1.MapGet("/instruments", (HttpContext context) =>
            context.Participant().Venue.Instruments.Values.OrderBy(i => i.Symbol, StringComparer.Ordinal)
                .Select(i => i.ToView()));
        v1.MapOrders();

        // Outside the group because a browser cannot send a header here, so a key may arrive as the
        // first message instead.
        app.MapGet("/v1/stream", StreamEndpoint.AcceptAsync);

        return app;
    }

    private static IResult Health(VenueDirectory directory) =>
        directory.Venues.All(v => v.Host.Status == Hosting.VenueHostStatus.Running)
            ? Results.Text("ok")
            : Results.Text("a venue is not running", statusCode: StatusCodes.Status503ServiceUnavailable);
}
