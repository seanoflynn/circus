using System.Text.Json.Serialization;

namespace Circus.Api.Contracts;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(DepthChanged), "depth")]
[JsonDerivedType(typeof(Traded), "trade")]
[JsonDerivedType(typeof(MarketStatusChanged), "status")]
[JsonDerivedType(typeof(IndicativePrice), "indicative")]
public abstract record MarketUpdate(DateTime Time);

public sealed record PriceLevel(decimal Price, int Quantity, int OrderCount);

// The level at this price is now this. A quantity of zero means it is gone.
public sealed record LevelUpdate(ApiSide Side, decimal Price, int Quantity, int OrderCount);

public sealed record DepthChanged(DateTime Time, IReadOnlyList<LevelUpdate> Levels) : MarketUpdate(Time);

public sealed record Traded(DateTime Time, string TradeId, decimal Price, int Quantity) : MarketUpdate(Time);

// LimitState says which way a market is locked at its price limit, when it is.
public sealed record MarketStatusChanged(DateTime Time, ApiMarketStatus Status, string Reason,
    DateTime? ResumesAt, ApiSide? LimitState) : MarketUpdate(Time);

public sealed record IndicativePrice(DateTime Time, decimal? Price, int Quantity) : MarketUpdate(Time);
