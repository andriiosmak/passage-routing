using Passage.Routing.Contracts;

namespace Passage.Routing.Algorithms;

// A resolved geographic position and its endpoint policy.
internal sealed record ResolvedRouteStop(GeoPoint Position, bool IsCoordinate)
{
    internal RouteStop? Requested { get; init; }
    internal static ResolvedRouteStop Resolve(RouteStop stop) =>
        new(Approaches.PortApproachCatalog.ResolvePosition(stop), stop.Kind == RouteStopKind.Coordinate)
        {
            Requested = stop
        };
}
