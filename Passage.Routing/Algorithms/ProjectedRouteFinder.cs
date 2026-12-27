using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;

namespace Passage.Routing.Algorithms;

// Joins positions along existing network edges without inventing connections between unrelated lines.
internal static class ProjectedRouteFinder
{
    internal static IReadOnlyList<GeoPoint> Find(
        MaritimeNetwork network,
        NetworkAttachment origin,
        NetworkAttachment destination,
        CancellationToken cancellationToken
    ) {
        cancellationToken.ThrowIfCancellationRequested();
        if (MaritimeNetwork.Identity(origin.Point) == MaritimeNetwork.Identity(destination.Point))
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.SameNetworkVertex);
        }
        var originStart = network.GetNode(origin.Start);
        var originEnd = network.GetNode(origin.End);
        var destinationStart = network.GetNode(destination.Start);
        var destinationEnd = network.GetNode(destination.End);
        if ((originStart == destinationStart && originEnd == destinationEnd) ||
            (originStart == destinationEnd && originEnd == destinationStart))
        {
            return [origin.Point, destination.Point];
        }

        return FindBetweenEdges(network, origin, destination, cancellationToken);
    }

    internal static IReadOnlyList<GeoPoint> FindBetweenEdges(
        MaritimeNetwork network,
        NetworkAttachment origin,
        NetworkAttachment destination,
        CancellationToken cancellationToken
    ) {
        IReadOnlyList<GeoPoint>? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var start in new[] { origin.Start, origin.End })
        {
            foreach (var end in new[] { destination.Start, destination.End })
            {
                cancellationToken.ThrowIfCancellationRequested();
                IReadOnlyList<GeoPoint> middle;
                try
                {
                    middle = network.GetNode(start) == network.GetNode(end) ? [start] :
                        MaritimePathFinder.Find(network, start, end, cancellationToken);
                }
                catch (MaritimeRouteUnavailableException exception) when (exception.Reason == MaritimeRouteFailure.NoPath)
                {
                    continue;
                }
                var candidate = new List<GeoPoint> { origin.Point };
                foreach (var point in middle.Append(destination.Point))
                {
                    if (candidate[^1] != point)
                    {
                        candidate.Add(point);
                    }
                }
                var distance = GeographicDistance.NauticalMiles(candidate);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
        }
        return best ?? throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.NoPath);
    }
}
