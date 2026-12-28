using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Network;

namespace Passage.Routing.Algorithms;

// Ports compacted Dijkstra and phantom endpoints without mutating the shared network.
internal static class MaritimePathFinder
{
    internal static IReadOnlyList<GeoPoint> Find(
        MaritimeNetwork network,
        GeoPoint origin,
        GeoPoint destination,
        CancellationToken cancellationToken
    ) {
        var start = network.GetNode(origin);
        var end = network.GetNode(destination);
        if (origin == destination)
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.SameNetworkVertex);
        }
        if (!network.ContainsNode(start) || !network.ContainsNode(end))
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.NoPath);
        }
        var graph = network.SearchGraph(start, end);
        AddEndpoint(start, network, graph, cancellationToken);
        AddEndpoint(end, network, graph, cancellationToken);
        var queue = new RouteQueue();
        queue.Push(new(0, start, null));
        var costs = new Dictionary<int, double> { [start] = 0 };
        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = queue.Pop();
            if (current.Cost > costs[current.Node]) continue;
            if (current.Node == end)
            {
                var nodes = new List<int>();
                for (var state = current; state is not null; state = state.Previous)
                {
                    nodes.Add(state.Node);
                }
                nodes.Reverse();
                var points = new List<GeoPoint>();
                for (var i = 1; i < nodes.Count; i++)
                {
                    points.AddRange(graph[nodes[i - 1]][nodes[i]].Points);
                }
                points.Add(network.Coordinates[end]);
                if (points.Count < 2)
                {
                    throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.NoPath);
                }
                return points;
            }
            foreach (var (next, edge) in graph[current.Node])
            {
                var cost = current.Cost + edge.Weight;
                if (double.IsFinite(cost) && (!costs.TryGetValue(next, out var previous) || cost < previous))
                {
                    costs[next] = cost;
                    queue.Push(new(cost, next, current));
                }
            }
        }
        throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.NoPath);
    }

    private static void AddEndpoint(
        int node,
        MaritimeNetwork network,
        OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>> graph,
        CancellationToken cancellationToken
    ) {
        if (graph.ContainsKey(node))
        {
            return;
        }
        var outgoing = new OrderedDictionary<int, NetworkEdge>();
        var incoming = new OrderedDictionary<int, NetworkEdge>();
        foreach (var (neighbor, first) in network.Neighbors(node))
        {
            var previous = node;
            var current = neighbor;
            var weight = first.Weight;
            var reverseWeight = network.Edge(neighbor, node).Weight;
            var interior = new List<GeoPoint>();
            var visited = new HashSet<int>();
            while (!graph.ContainsKey(current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!visited.Add(current))
                {
                    throw new InvalidOperationException("Invalid compacted maritime network cycle.");
                }
                var next = network.Neighbors(current).First(edge => edge.Key != previous);
                weight += next.Value.Weight;
                reverseWeight += network.Edge(next.Key, current).Weight;
                interior.Add(network.Coordinates[current]);
                previous = current;
                current = next.Key;
            }
            if (current == node)
            {
                continue;
            }
            if (!outgoing.TryGetValue(current, out var existing) || existing.Weight > weight)
            {
                outgoing[current] = new(
                    weight,
                    Array.AsReadOnly(new[] { network.Coordinates[node] }.Concat(interior).ToArray())
                );
            }
            if (!incoming.TryGetValue(current, out var reverse) || reverse.Weight > reverseWeight)
            {
                incoming[current] = new(
                    reverseWeight,
                    Array.AsReadOnly(
                        new[] { network.Coordinates[current] }.Concat(interior.AsEnumerable().Reverse()).ToArray()
                    )
                );
            }
        }
        graph.Add(node, outgoing);
        foreach (var (neighbor, edge) in incoming)
        {
            var adjacent = new OrderedDictionary<int, NetworkEdge>(graph[neighbor]);
            adjacent[node] = edge;
            graph[neighbor] = adjacent;
        }
    }

    // Retains the exact predecessor chain associated with each queued cost.
    private sealed record RouteState(double Cost, int Node, RouteState? Previous);

    // Matches tinyqueue's binary-heap tie behaviour for deterministic reference paths.
    private sealed class RouteQueue
    {
        private readonly List<RouteState> _items = [];
        internal int Count { get { return _items.Count; } }

        internal void Push(RouteState item)
        {
            var position = _items.Count;
            _items.Add(item);
            while (position > 0)
            {
                var parent = (position - 1) >> 1;
                if (item.Cost >= _items[parent].Cost)
                {
                    break;
                }
                _items[position] = _items[parent];
                position = parent;
            }
            _items[position] = item;
        }

        internal RouteState Pop()
        {
            var top = _items[0];
            var bottom = _items[^1];
            _items.RemoveAt(_items.Count - 1);
            if (_items.Count == 0)
            {
                return top;
            }
            var position = 0;
            var half = _items.Count >> 1;
            while (position < half)
            {
                var child = (position << 1) + 1;
                var right = child + 1;
                if (right < _items.Count && _items[right].Cost < _items[child].Cost)
                {
                    child = right;
                }
                if (_items[child].Cost >= bottom.Cost)
                {
                    break;
                }
                _items[position] = _items[child];
                position = child;
            }
            _items[position] = bottom;
            return top;
        }
    }
}
