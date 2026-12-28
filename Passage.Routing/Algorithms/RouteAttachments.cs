using Passage.Routing.Approaches;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;

namespace Passage.Routing.Algorithms;

internal sealed record RouteAttachments(GeoPoint[] Vertices, NetworkAttachment[]? Edges)
{
    internal static RouteAttachments Resolve(
        IReadOnlyList<ResolvedRouteStop> stops, GeoPoint[] inputs, MaritimeNetwork network, CancellationToken cancellationToken
    )
    {
        var networkInputs = inputs.Select(
            (point, index) => network.Coastline is null ? point :
                stops[index].IsCoordinate ? PortApproachCatalog.ExactApproach(point)?[^1] ?? point : PortApproachCatalog.NetworkApproach(point)
        ).ToArray();
        var matches = new NetworkSnapper.Match[networkInputs.Length];
        var previous = networkInputs.Length > 2 ? new Dictionary<GeoPoint, NetworkSnapper.Match>() : null;
        for (var i = 0; i < networkInputs.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var point = networkInputs[i];
            if (i > 0 && point == networkInputs[i - 1])
            {
                matches[i] = matches[i - 1];
                continue;
            }
            if (previous is null || !previous.TryGetValue(point, out var match))
            {
                match = NetworkSnapper.Locate(point, network, cancellationToken);
                previous?.Add(point, match);
            }
            matches[i] = match;
        }
        var snapped = matches.Select(match => match.Vertex).ToArray();
        // Keep edge positions when vertex rounding collapses distinct stops.
        var needsProjection = Enumerable.Range(1, snapped.Length - 1).Any(index => snapped[index - 1] == snapped[index]);
        var attachments = needsProjection ? matches.Select(match => match.Projection).ToArray() : null;
        if (!needsProjection && inputs.Length == 2 &&
            (stops[0].IsCoordinate && stops[1].IsCoordinate ||
             (!stops[0].IsCoordinate && !stops[1].IsCoordinate && inputs.SequenceEqual(networkInputs) &&
              inputs.All(point => network.Coastline?.IsWater(point) == true &&
                                  PortApproachCatalog.HarbourApproach(point) is null &&
                                  PortApproachCatalog.VerifiedFairway(point) is null))))
        {
            // Sparse edges can send both ends away from the voyage. Only switch when
            // each projection also halves the distance to its network attachment.
            var span = GeographicDistance.Kilometers(inputs[0], inputs[1]);
            if (GeographicDistance.Kilometers(snapped[0], inputs[1]) > span &&
                GeographicDistance.Kilometers(snapped[1], inputs[0]) > span)
            {
                var projected = matches.Select(match => match.Projection).ToArray();
                if (projected.Select((attachment, index) =>
                    GeographicDistance.Kilometers(inputs[index], attachment.Point) * 2 <
                    GeographicDistance.Kilometers(inputs[index], snapped[index])).All(closer => closer))
                {
                    attachments = projected;
                }
            }
        }
        return new RouteAttachments(snapped, attachments);
    }
}
