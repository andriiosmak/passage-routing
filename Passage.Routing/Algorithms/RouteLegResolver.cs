using Passage.Routing.Approaches;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using System.Diagnostics;

namespace Passage.Routing.Algorithms;

// Resolve one ordered pair, preserving the original endpoints for coastal recovery.
internal sealed class RouteLegResolver(MaritimeNetwork network, bool reportNetworkPath, long started)
{
    internal IReadOnlyList<GeoPoint> Resolve(
        ResolvedRouteStop start, ResolvedRouteStop end, GeoPoint from, GeoPoint to,
        NetworkAttachment? first, NetworkAttachment? last, IReadOnlyList<GeoPoint>? bypass,
        Action<IReadOnlyList<GeoPoint>>? found, CancellationToken token)
    {
        var coastline = network.Coastline;
        var projected = first is not null && last is not null;
        var sharedGateway = projected && MaritimeNetwork.Identity(first!.Point) == MaritimeNetwork.Identity(last!.Point);
        try
        {
            IReadOnlyList<GeoPoint> leg;
            if (bypass is not null) leg = bypass;
            else if (sharedGateway && coastline is not null && start.Position != end.Position)
            {
                // The approach search must join distinct stops that project to one gateway.
                leg = [];
            }
            else
            {
                leg = projected ? ProjectedRouteFinder.Find(network, first!, last!, token) :
                    MaritimePathFinder.Find(network, from, to, token);
            }
            // A mapped lock may have less room than the coordinate clearance floor.
            // Look for another network path before doing costly coastal work on the shortcut.
            if (bypass is null && reportNetworkPath && !projected && !start.IsCoordinate && !end.IsCoordinate &&
                network.CanalLinks.Count > 0 && leg.Any(network.PassageWaypoints.Contains))
            {
                leg = OptionalChannel.FindBypass(network, leg, token, avoidUnclearCanals: true) ?? leg;
            }
            if (reportNetworkPath && !projected) found?.Invoke(leg);
            if (coastline is null) return leg;

            leg = new CoastalRouteRefiner(coastline, passageWaypoints: network.PassageWaypoints).Refine(leg, start.Position, end.Position, token,
                start.IsCoordinate, end.IsCoordinate);
            if (bypass is null && Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(2))
                return new CoastalNetworkRecovery(network, coastline).TryFind(start, end, leg, token) ?? leg;
            return leg;
        }
        catch (MaritimeRouteUnavailableException exception) when (
            bypass is null && exception.Reason == MaritimeRouteFailure.NoPath && coastline is not null)
        {
            var recovered = new CoastalNetworkRecovery(network, coastline).TryFind(start, end, null, token);
            if (recovered is null) throw;
            return recovered;
        }
    }
}
