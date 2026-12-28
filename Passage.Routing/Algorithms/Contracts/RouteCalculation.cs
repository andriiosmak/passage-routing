using Passage.Routing.Contracts;

namespace Passage.Routing.Algorithms;

// Calculated geometry retains schematic endpoint metadata for compatibility consumers.
internal sealed record RouteCalculation(IReadOnlyList<GeoPoint> Points, double DistanceNauticalMiles)
{
    internal RouteValidationStatus Status { get; init; }
    internal RouteValidationStatus PublicStatus =>
        ValidationUncertain && Status == RouteValidationStatus.IndexedClear ? RouteValidationStatus.Warning : Status;
    internal bool ValidationUncertain { get; init; }
    internal IReadOnlyList<GeoPoint> WaterPoints => WaterRouteGeometry.Points(Points);
}
