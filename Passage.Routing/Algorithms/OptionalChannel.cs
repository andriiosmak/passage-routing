using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;

namespace Passage.Routing.Algorithms;

// Compares an optional shortcut with a route around it, leaving terminal attachments unchanged.
internal static class OptionalChannel
{
    private const double BankProbeKilometers = 3;
    private const double MinimumSaving = .20;

    internal static bool PreferBypass(RouteCalculation shortcut, RouteCalculation bypass) =>
        shortcut.ValidationUncertain != bypass.ValidationUncertain
            ? shortcut.ValidationUncertain
            : shortcut.DistanceNauticalMiles > (1 - MinimumSaving) * bypass.DistanceNauticalMiles;

    internal static IReadOnlyList<GeoPoint>? FindBypass(
        MaritimeNetwork network,
        IReadOnlyList<GeoPoint> path,
        CancellationToken token,
        IReadOnlyList<GeoPoint>? refined = null,
        bool avoidUnclearCanals = false
    ) {
        if (path.Count < 2 || OpenSeaClearanceConfiguration.RoutingIndex is not { } index) return null;
        var shore = index.ForSearch();
        var firstOpen = 0;
        var lastOpen = path.Count - 1;
        var excluded = new HashSet<(int, int)>();
        for (var i = 1; i < path.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var a = path[i - 1];
            var b = path[i];
            if (avoidUnclearCanals)
            {
                if (!network.CanalLinks.Contains((a, b)) && !network.CanalLinks.Contains((b, a))) continue;
                if (StrictGeography.Shared.CanTravel(a, b, token)) continue;
                excluded.Add((network.GetNode(a), network.GetNode(b)));
                excluded.Add((network.GetNode(b), network.GetNode(a)));
                continue;
            }
            if (!network.CanalLinks.Contains((a, b)) && !network.CanalLinks.Contains((b, a)))
            {
                // Keep the harbour approaches and named sea passages. Unlabelled channels
                // have banks on both sides, unlike a route passing one exposed headland.
                if (i == 1 || i == path.Count - 1 || network.PassageLinks.Contains((a, b)) ||
                    network.PassageLinks.Contains((b, a)) || !StrictGeography.Shared.IsNarrowPassage(a, b, token)) continue;
                var center = GlobalLandDetourRefiner.OffshoreOffset(a, b, .5, 0);
                if (shore.IsClear(center, GlobalLandDetourRefiner.OffshoreOffset(a, b, .5, -BankProbeKilometers), 0, token) ||
                    shore.IsClear(center, GlobalLandDetourRefiner.OffshoreOffset(a, b, .5, BankProbeKilometers), 0, token)) continue;
                // A coarse graph edge may already have been routed around offshore.
                if (refined is not null && !refined.Zip(refined.Skip(1)).Any(
                    edge => !edge.First.IsPortReference && !edge.Second.IsPortReference &&
                        GeographicDistance.SegmentKilometers(center, edge.First, edge.Second) <= BankProbeKilometers
                )) continue;
                // Do not close off a river or harbour before it reaches open water.
                while (firstOpen < i && !shore.IsClear(path[firstOpen], path[firstOpen], BankProbeKilometers, token)) firstOpen++;
                while (lastOpen >= i && !shore.IsClear(path[lastOpen], path[lastOpen], BankProbeKilometers, token)) lastOpen--;
                if (firstOpen >= i || lastOpen < i) continue;
            }
            var first = network.GetNode(a);
            var second = network.GetNode(b);
            excluded.Add((first, second));
            excluded.Add((second, first));
        }
        if (excluded.Count == 0) return null;

        // Use the original edges. Compaction can discard the longer of two parallel paths.
        var start = network.GetNode(path[0]);
        var end = network.GetNode(path[^1]);
        var queue = new PriorityQueue<(int Node, double Cost), double>();
        var costs = new Dictionary<int, double> { [start] = 0 };
        var previous = new Dictionary<int, int>();
        queue.Enqueue((start, 0), 0);
        while (queue.TryDequeue(out var current, out _))
        {
            token.ThrowIfCancellationRequested();
            if (current.Cost > costs[current.Node]) continue;
            if (current.Node == end)
            {
                var result = new List<GeoPoint> { path[^1] };
                for (var node = end; node != start;)
                {
                    node = previous[node];
                    result.Add(network.Coordinates[node]);
                }
                result.Reverse();
                return result;
            }
            foreach (var (next, edge) in network.Neighbors(current.Node))
            {
                if (excluded.Contains((current.Node, next))) continue;
                var cost = current.Cost + edge.Weight;
                if (costs.TryGetValue(next, out var best) && cost >= best) continue;
                costs[next] = cost;
                previous[next] = current.Node;
                queue.Enqueue((next, cost), cost + GeographicDistance.Kilometers(network.Coordinates[next], path[^1]));
            }
        }
        return null;
    }

    // A repeated vertex encloses a zero-progress excursion. Never erase a stop or a mandatory guide.
    internal static IReadOnlyList<GeoPoint> RemoveLoops(IReadOnlyList<GeoPoint> path, IReadOnlySet<GeoPoint> keep)
    {
        var output = new List<GeoPoint>();
        var positions = new Dictionary<GeoPoint, int>();
        foreach (var point in path)
        {
            if (keep.Contains(point) || point.IsCoordinateEndpoint || point.IsPortReference) positions.Clear();
            else if (positions.TryGetValue(point, out var seen))
            {
                while (output.Count > seen + 1)
                {
                    positions.Remove(output[^1]);
                    output.RemoveAt(output.Count - 1);
                }
                continue;
            }
            else positions.Add(point, output.Count);
            output.Add(point);
        }
        return output;
    }
}
