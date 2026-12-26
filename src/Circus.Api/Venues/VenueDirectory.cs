using Circus.Api.Security;
using Circus.Hosting;
using Circus.Time;
using Microsoft.Extensions.Options;

namespace Circus.Api.Venues;

public sealed record Participant(Venue Venue, string CompanyId);

// Every configured venue, and who may use which. A key belongs to one company in one venue, so a
// request never has to name either.
public sealed class VenueDirectory : IHostedService, IAsyncDisposable
{
    private readonly Dictionary<string, Venue> _venues = new();
    private readonly Dictionary<string, Participant> _participants = new();
    private readonly VenueRegistry _registry;

    public VenueDirectory(IOptions<Dictionary<string, VenueOptions>> options, ILogger<VenueDirectory> logger)
    {
        _registry = new VenueRegistry(host =>
            logger.LogCritical(host.Failure, "Venue {Venue} has stopped after a fault", host.Id));

        var clock = new MonotonicClock();

        foreach (var (id, venueOptions) in options.Value)
        {
            var venue = Venue.Create(id, venueOptions, clock);
            _venues.Add(id, venue);

            foreach (var participant in venueOptions.Participants)
                Register(venue, participant);
        }
    }

    public IReadOnlyCollection<Venue> Venues => _venues.Values;

    public Participant? Authenticate(string apiKey) => _participants.GetValueOrDefault(ApiKeys.Hash(apiKey));

    public Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var venue in _venues.Values)
            _registry.Start(venue.Host);

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken) => await _registry.DisposeAsync();

    public async ValueTask DisposeAsync() => await _registry.DisposeAsync();

    private void Register(Venue venue, ParticipantOptions options)
    {
        var company = options.CompanyId;

        if (string.IsNullOrWhiteSpace(company) || company.Length > OrderBook.MaxIdLength)
            throw new ArgumentException($"venue {venue.Id} has a participant with an unusable company id");
        if (company.StartsWith(Venue.BotPrefix, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"{company} in venue {venue.Id} could be mistaken for a bot");
        if (!ApiKeys.IsHash(options.ApiKeyHash))
            throw new ArgumentException($"{company} in venue {venue.Id} needs the SHA-256 of an API key, in hex");
        if (!_participants.TryAdd(options.ApiKeyHash.ToLowerInvariant(), new Participant(venue, company)))
            throw new ArgumentException($"{company} in venue {venue.Id} shares an API key with someone else");
    }
}
