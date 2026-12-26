using Circus.Actions;
using Circus.Api.Contracts;
using Circus.Api.Security;
using Circus.Api.Venues;
using Circus.Events;
using Circus.Hosting;

namespace Circus.Api.Orders;

public static class OrderEndpoints
{
    public static void MapOrders(this RouteGroupBuilder v1)
    {
        v1.MapGet("/orders", ListAsync);
        v1.MapPost("/orders", PlaceAsync);
        v1.MapPatch("/orders/{symbol}/{clientOrderId}", AmendAsync);
        v1.MapDelete("/orders/{symbol}/{clientOrderId}", CancelAsync);
    }

    private static Task<IResult> ListAsync(HttpContext context, string? symbol = null)
    {
        var participant = context.Participant();

        return Answered(async () =>
        {
            var orders = await participant.Venue.Host.InvokeAsync(_ =>
                participant.Venue.OrdersOf(participant.CompanyId).OpenOrders.All);

            return Results.Ok(orders.Where(o => symbol == null || o.Instrument.Symbol == symbol)
                .Select(o => o.ToView()));
        });
    }

    private static Task<IResult> PlaceAsync(PlaceOrderRequest request, HttpContext context)
    {
        if (!request.TryToAction(context.Participant().CompanyId, out var action, out var error))
            return Task.FromResult(Problem(StatusCodes.Status400BadRequest, error!));

        return SendAsync(context.Participant(), action!, StatusCodes.Status201Created);
    }

    private static Task<IResult> AmendAsync(string symbol, string clientOrderId, AmendOrderRequest request,
        HttpContext context) =>
        SendAsync(context.Participant(),
            request.ToAction(context.Participant().CompanyId, symbol, clientOrderId), StatusCodes.Status200OK);

    // The engine wants every message to carry an id of its own. A cancel's is of no use to the client,
    // so it is made up here unless one was asked for.
    private static Task<IResult> CancelAsync(string symbol, string clientOrderId, HttpContext context,
        string? cancelId = null) =>
        SendAsync(context.Participant(), new CancelOrder
        {
            Symbol = symbol, CompanyId = context.Participant().CompanyId,
            ClientOrderId = cancelId ?? Guid.NewGuid().ToString("N"), PreviousClientOrderId = clientOrderId
        }, StatusCodes.Status200OK);

    private static Task<IResult> SendAsync(Participant participant, OrderAction action, int successStatus)
    {
        if (!participant.Venue.Instruments.ContainsKey(action.Symbol))
            return Task.FromResult(Problem(StatusCodes.Status404NotFound,
                $"no instrument called {action.Symbol} in this venue", "unknownInstrument"));

        return Answered(async () =>
        {
            var events = await participant.Venue.Host.InvokeAsync(loop => Execute(loop, action));

            if (events.OfType<OrderRejectedEvent>().FirstOrDefault() is { } rejected)
                return Rejected(rejected);

            // The last word on the order, since matching may have filled or cancelled it already.
            var order = events.OfType<OrderConfirmedEvent>().Last().Order.ToView();
            return Results.Json(order, statusCode: successStatus);
        });
    }

    // Everything this action did to the order it names, in the turn it was submitted.
    private static IReadOnlyList<OrderEvent> Execute(VenueLoop loop, OrderAction action)
    {
        loop.Submit(action);

        var dispatched = loop.Pump().Dispatched.Last(d =>
            d.Action is OrderAction own && own.CompanyId == action.CompanyId &&
            own.ClientOrderId == action.ClientOrderId && own.GetType() == action.GetType());

        return dispatched.Events.OfType<OrderEvent>()
            .Where(e => e.CompanyId == action.CompanyId && e.ClientOrderId == action.ClientOrderId)
            .ToList();
    }

    private static async Task<IResult> Answered(Func<Task<IResult>> work)
    {
        try
        {
            return await work();
        }
        catch (VenueBusyException)
        {
            return Problem(StatusCodes.Status503ServiceUnavailable, "the venue is busy, so try again", "venueBusy");
        }
        catch (VenueStoppedException)
        {
            return Problem(StatusCodes.Status503ServiceUnavailable, "the venue is not running", "venueStopped");
        }
    }

    private static IResult Rejected(OrderRejectedEvent rejected) =>
        Problem(rejected.Reason switch
        {
            OrderRejectedReason.OrderNotInBook => StatusCodes.Status404NotFound,
            OrderRejectedReason.OrderInBook or OrderRejectedReason.OrderIdAlreadyUsed
                or OrderRejectedReason.TooLateToCancel => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity
        }, "the venue rejected this", ApiJson.Name(rejected.Reason));

    private static IResult Problem(int status, string detail, string reason = "invalidRequest") =>
        Results.Problem(detail, statusCode: status,
            extensions: new Dictionary<string, object?> {["reason"] = reason});
}
