using Passage.Routing.Contracts;

namespace Passage.Routing.Algorithms;

// Calculated geometry retains schematic endpoint metadata for compatibility consumers.
internal sealed record RouteCalculation(IReadOnlyList<GeoPoint> Points, double DistanceNauticalMiles)
{
    internal bool ValidationUncertain { get; init; }
    internal IReadOnlyList<GeoPoint> WaterPoints => WaterRouteGeometry.Points(Points);
}
