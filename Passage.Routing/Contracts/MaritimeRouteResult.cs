namespace Passage.Routing.Contracts;

// Contains a calculated route and its distance.
public sealed record MaritimeRouteResult(IReadOnlyList<GeoPoint> Points, double? DistanceNauticalMiles)
{
    public bool ValidationUncertain { get; init; }
}
