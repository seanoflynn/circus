using Circus.Api.Venues;

namespace Circus.Api.Streaming;

public static class StreamEndpoint
{
    public static async Task AcceptAsync(HttpContext context, VenueDirectory directory,
        IHostApplicationLifetime lifetime, ILogger<StreamConnection> logger)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
            context.Response.Headers.Upgrade = "websocket";
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted,
            lifetime.ApplicationStopping);

        var connection = new StreamConnection(socket, directory, logger);
        await connection.RunAsync(context.Features.Get<Participant>(), stopping.Token);
    }
}
