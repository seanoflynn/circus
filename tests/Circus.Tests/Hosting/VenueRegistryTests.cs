using Circus.Actions;
using Circus.Hosting;
using NUnit.Framework;
using static Circus.Tests.Hosting.HostedVenue;

namespace Circus.Tests.Hosting;

[TestFixture]
public class VenueRegistryTests
{
    private static readonly HaltTrading Crash = new() {Symbol = Gold.Symbol};

    [Test]
    public async Task OneVenueCrashing_LeavesTheOthersTrading()
    {
        var reported = new TaskCompletionSource<VenueHost>();
        await using var registry = new VenueRegistry(host => reported.TrySetResult(host));
        var doomed = LiveVenue.Create("doomed", book: new LiveVenue.ExplodingBook());
        var healthy = LiveVenue.Create("healthy");
        registry.Start(doomed);
        registry.Start(healthy);

        await doomed.InvokeAsync(venue => venue.Submit(Crash)).Soon();

        Assert.AreSame(doomed, await reported.Task.Soon());
        Assert.AreEqual(VenueHostStatus.Faulted, doomed.Status);
        Assert.AreEqual("boom", doomed.Failure.Message);
        Assert.Throws<VenueStoppedException>(() => doomed.InvokeAsync(_ => 1));

        var result = await healthy.InvokeAsync(venue =>
        {
            venue.Submit(Limit("Buyer", "B1", Side.Buy, 3, 100));
            return venue.Pump();
        }).Soon();
        Assert.IsNotEmpty(result.Published);
    }

    [Test]
    public async Task ACrashInsideACallersOwnPump_AlsoStopsTheVenue()
    {
        await using var registry = new VenueRegistry();
        var doomed = LiveVenue.Create("doomed", book: new LiveVenue.ExplodingBook());
        registry.Start(doomed);

        Assert.ThrowsAsync<InvalidOperationException>(() => doomed.InvokeAsync(venue =>
        {
            venue.Submit(Crash);
            return venue.Pump();
        }).Soon());

        await doomed.Completion.Soon();
        Assert.AreEqual(VenueHostStatus.Faulted, doomed.Status);
    }

    [Test]
    public async Task ACrashInATicker_StopsThatVenue()
    {
        await using var registry = new VenueRegistry();
        var doomed = LiveVenue.Create("doomed");
        doomed.AddTicker(TimeSpan.FromMilliseconds(1), _ => throw new InvalidOperationException("bad agent"));
        registry.Start(doomed);

        await doomed.Completion.Soon();

        Assert.AreEqual("bad agent", doomed.Failure.Message);
    }

    [Test]
    public async Task ADuplicateId_Refused_WithoutTouchingTheFirst()
    {
        await using var registry = new VenueRegistry();
        var first = LiveVenue.Create("same");
        registry.Start(first);

        await using var second = LiveVenue.Create("same");
        Assert.Throws<ArgumentException>(() => registry.Start(second));

        Assert.IsTrue(registry.TryGet("same", out var found));
        Assert.AreSame(first, found);
        Assert.AreEqual(VenueHostStatus.Running, first.Status);
    }

    [Test]
    public async Task Removing_StopsTheVenueAndFreesItsName()
    {
        await using var registry = new VenueRegistry();
        var host = LiveVenue.Create("gone");
        registry.Start(host);

        Assert.IsTrue(await registry.RemoveAsync("gone").Soon());

        Assert.AreEqual(VenueHostStatus.Stopped, host.Status);
        Assert.IsFalse(await registry.RemoveAsync("gone").Soon());
        registry.Start(LiveVenue.Create("gone"));
    }
}
