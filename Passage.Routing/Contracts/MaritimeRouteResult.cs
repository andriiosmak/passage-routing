namespace Passage.Routing.Contracts;

// Contains a calculated route and its distance.
public sealed record MaritimeRouteResult(IReadOnlyList<GeoPoint> Points, double? DistanceNauticalMiles)
{
    /// <summary>Historical payloads default to Unknown. Only IndexedClear certifies full index checks.</summary>
    public RouteValidationStatus ValidationStatus { get; init; }
    public bool ValidationUncertain { get; init; }
}
