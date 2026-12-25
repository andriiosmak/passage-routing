using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;

namespace Passage.Routing.Algorithms;

// Provides reference vertex snapping and precise edge attachments when distinct stops collapse onto one vertex.
internal static class NetworkSnapper
{
    internal static NetworkAttachment SnapToSegment(GeoPoint point, MaritimeNetwork network, CancellationToken cancellationToken)
    {
        NetworkAttachment? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var line in network.EligibleLines)
        {
            for (var index = 1; index < line.Points.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var start = line.Points[index - 1];
                var end = line.Points[index];
                if (MaritimeNetwork.Identity(start) == MaritimeNetwork.Identity(end))
                {
                    continue;
                }
                var projection = GeographicDistance.ClosestPointOnSegment(point, start, end);
                var distance = GeographicDistance.Kilometers(point, projection);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = new(projection, start, end);
                }
            }
        }
        return best ?? throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.CannotSnap);
    }

    internal static GeoPoint Snap(GeoPoint point, MaritimeNetwork network, CancellationToken cancellationToken)
    {
        NetworkLine? bestLine = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var line in network.EligibleLines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var distance = double.PositiveInfinity;
            for (var i = 1; i < line.Points.Count; i++)
            {
                distance = Math.Min(
                    distance,
                    GeographicDistance.SegmentKilometers(point, line.Points[i - 1], line.Points[i])
                );
            }
            if (distance < bestDistance)
            {
                bestLine = line;
                bestDistance = distance;
            }
        }
        if (bestLine is null)
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.CannotSnap);
        }
        GeoPoint? bestPoint = null;
        bestDistance = double.PositiveInfinity;
        foreach (var vertex in bestLine.Points)
        {
            var distance = GeographicDistance.Kilometers(point, vertex);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestPoint = vertex;
            }
        }
        return bestPoint ?? throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.CannotSnap);
    }
}
