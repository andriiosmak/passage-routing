namespace Passage.Routing.Contracts;

// Water geometry for one pair of requested stops; its endpoints are the resolved water anchors.
public sealed record RouteLeg(
    RouteStop Departure,
    RouteStop Arrival,
    IReadOnlyList<GeoPoint> WaterPoints,
    double DistanceNauticalMiles
)
{
    /// <summary>Historical payloads default to Unknown. Only IndexedClear certifies full index checks.</summary>
    public RouteValidationStatus ValidationStatus { get; init; }
    public bool ValidationUncertain { get; init; }
}
