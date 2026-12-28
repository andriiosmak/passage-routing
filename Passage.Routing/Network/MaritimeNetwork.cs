using Passage.Routing.Contracts;
using Passage.Routing.Coastal;

namespace Passage.Routing.Network;

// Owns the shared network; callers receive only read-only lines or request-local graph copies.
internal sealed class MaritimeNetwork
{
    private readonly OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>> _source;
    private readonly OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>> _compacted;
    private readonly Dictionary<(long, long), int> _identities;
    private readonly Lazy<int[]> _components;
    internal Coastline? Coastline { get; }
    internal IReadOnlyList<NetworkLine> Lines { get; }
    internal IReadOnlyList<NetworkLine> EligibleLines { get; }
    internal IReadOnlyList<GeoPoint> Coordinates { get; }
    internal IReadOnlySet<(GeoPoint, GeoPoint)> CanalLinks { get; }
    internal IReadOnlySet<GeoPoint> PassageWaypoints { get; }
    internal IReadOnlySet<(GeoPoint, GeoPoint)> PassageLinks { get; }

    internal MaritimeNetwork(
        IReadOnlyList<NetworkLine> lines,
        IReadOnlyList<NetworkLine> eligibleLines,
        GeoPoint[] coordinates,
        Dictionary<(long, long), int> identities,
        OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>> source,
        OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>> compacted,
        Coastline? coastline
    ) {
        Coastline = coastline;
        Lines = lines;
        EligibleLines = eligibleLines;
        Coordinates = Array.AsReadOnly(coordinates);
        var passages = eligibleLines.Where(line => line.Passage is not null).ToArray();
        CanalLinks = passages.Where(line => line.Passage is "kiel" or "suez" or "panama" or "corinth")
            .SelectMany(line => line.Points.Zip(line.Points.Skip(1))).ToHashSet();
        PassageWaypoints = passages.SelectMany(line => line.Points).ToHashSet();
        PassageLinks = passages.SelectMany(line => line.Points.Zip(line.Points.Skip(1))).ToHashSet();
        _identities = identities;
        _source = source;
        _compacted = compacted;
        _components = new(BuildComponents);
    }

    internal bool CanAttach(GeoPoint point) =>
        _identities.TryGetValue(Identity(point), out var node) && _source.ContainsKey(node);

    internal int GetNode(GeoPoint point)
    {
        return _identities[Identity(point)];
    }

    internal bool ContainsNode(int node)
    {
        return _source.ContainsKey(node);
    }

    internal int ComponentOf(GeoPoint point) => _components.Value[GetNode(point)];

    private int[] BuildComponents()
    {
        var components = Enumerable.Repeat(-1, Coordinates.Count).ToArray();
        var pending = new Queue<int>();
        foreach (var node in _source.Keys)
        {
            if (components[node] >= 0)
            {
                continue;
            }
            components[node] = node;
            pending.Enqueue(node);
            while (pending.TryDequeue(out var current))
            {
                foreach (var neighbor in _source[current].Keys)
                {
                    if (components[neighbor] == -1)
                    {
                        components[neighbor] = node;
                        pending.Enqueue(neighbor);
                    }
                }
            }
        }
        return components;
    }

    internal IEnumerable<KeyValuePair<int, NetworkEdge>> Neighbors(int node)
    {
        foreach (var edge in _source[node])
        {
            yield return edge;
        }
    }

    internal NetworkEdge Edge(int start, int end)
    {
        return _source[start][end];
    }

    // Only the two endpoint rows and their neighbors can change during attachment.
    internal OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>> SearchGraph(int start, int end) =>
        _compacted.ContainsKey(start) && _compacted.ContainsKey(end) ? _compacted : new(_compacted);

    internal OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>> CopyGraph()
    {
        return Clone(_compacted);
    }

    internal static OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>> Clone(
        OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>> graph
    ) {
        var result = new OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>>();
        foreach (var (node, edges) in graph) result.Add(node, new(edges));
        return result;
    }

    internal static (long, long) Identity(GeoPoint point)
    {
        // JavaScript Math.round rounds midpoint ties towards positive infinity, not to even.
        var longitude = Math.Abs(point.Longitude) == 180 ? -180 : point.Longitude;
        return ((long)Math.Floor(longitude / 1e-5 + 0.5), (long)Math.Floor(point.Latitude / 1e-5 + 0.5));
    }
}
