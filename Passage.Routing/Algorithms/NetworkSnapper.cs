using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;

namespace Passage.Routing.Algorithms;

// Provides reference vertex snapping and precise edge attachments when distinct stops collapse onto one vertex.
internal static class NetworkSnapper
{
    internal readonly record struct Match(GeoPoint Vertex, NetworkAttachment Projection);

    internal static NetworkAttachment SnapToSegment(GeoPoint point, MaritimeNetwork network, CancellationToken cancellationToken) =>
        Locate(point, network, cancellationToken).Projection;

    internal static GeoPoint Snap(GeoPoint point, MaritimeNetwork network, CancellationToken cancellationToken) =>
        Locate(point, network, cancellationToken).Vertex;

    // A single pass supplies both results. Ties retain the original network order.
    internal static Match Locate(GeoPoint point, MaritimeNetwork network, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        NetworkLine? bestLine = null;
        NetworkAttachment? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var line in network.EligibleLines)
        {
            for (var index = 1; index < line.Points.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var start = line.Points[index - 1];
                var end = line.Points[index];
                if (MaritimeNetwork.Identity(start) == MaritimeNetwork.Identity(end) ||
                    !network.CanAttach(start) || !network.CanAttach(end))
                {
                    continue;
                }
                var projection = GeographicDistance.ClosestPointOnSegment(point, start, end);
                var distance = GeographicDistance.Kilometers(point, projection);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestLine = line;
                    best = new(projection, start, end);
                }
            }
        }
        if (bestLine is null || best is null)
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.CannotSnap);
        GeoPoint? bestPoint = null;
        bestDistance = double.PositiveInfinity;
        foreach (var vertex in bestLine.Points)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!network.CanAttach(vertex)) continue;
            var distance = GeographicDistance.Kilometers(point, vertex);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestPoint = vertex;
            }
        }
        return new Match(bestPoint ?? throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.CannotSnap), best);
    }
}
