using System.Collections.Concurrent;

namespace Circus.Hosting;

// Venues sharing a process and nothing else. One that faults stays here to be asked why, and the
// rest do not notice.
public sealed class VenueRegistry : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, VenueHost> _hosts = new();
    private readonly Action<VenueHost>? _onFaulted;

    public VenueRegistry(Action<VenueHost>? onFaulted = null)
    {
        _onFaulted = onFaulted;
    }

    public IReadOnlyCollection<VenueHost> Hosts => _hosts.Values.ToArray();

    public void Start(VenueHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (!_hosts.TryAdd(host.Id, host))
            throw new ArgumentException($"a venue named {host.Id} is already registered", nameof(host));

        host.Start();
        _ = ReportFaultAsync(host);
    }

    public bool TryGet(string id, out VenueHost? host) => _hosts.TryGetValue(id, out host);

    public async Task<bool> RemoveAsync(string id)
    {
        if (!_hosts.TryRemove(id, out var host)) return false;

        await host.StopAsync();
        return true;
    }

    public async ValueTask DisposeAsync() => await Task.WhenAll(_hosts.Keys.Select(RemoveAsync));

    private async Task ReportFaultAsync(VenueHost host)
    {
        await host.Completion;

        if (host.Status == VenueHostStatus.Faulted)
            _onFaulted?.Invoke(host);
    }
}
