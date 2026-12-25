namespace Passage.Routing.Contracts;

// Ordered water legs preserve intermediate stop identity without inventing unchecked connecting edges.
public sealed record CalculatedRoute(IReadOnlyList<RouteLeg> Legs, double DistanceNauticalMiles, string DatasetVersion)
{
    public string EngineVersion { get; init; } = RoutingData.EngineVersion;
}
