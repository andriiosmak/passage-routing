using Passage.Routing.Contracts;
using Passage.Routing.Coastal;
using Passage.Routing.Geography;

namespace Passage.Routing.Network;

// Ports geojson-path-finder 2.1.0 topology, symmetric weights and degree-two compaction.
internal static class MaritimeGraphBuilder
{
    internal static MaritimeNetwork Build(
        IReadOnlyList<NetworkLine> lines,
        Coastline? coastline = null,
        IReadOnlySet<string>? excludedPassages = null
    ) {
        excludedPassages ??= NetworkCorrections.ExcludedPassages;
        var identities = new Dictionary<(long, long), int>();
        var coordinates = new List<GeoPoint>();
        foreach (var line in lines)
        {
            foreach (var point in line.Points)
            {
                var key = MaritimeNetwork.Identity(point);
                if (identities.TryGetValue(key, out var existing))
                {
                    coordinates[existing] = point;
                }
                else
                {
                    identities.Add(key, coordinates.Count);
                    coordinates.Add(point);
                }
            }
        }
        var eligibleLines = Array.AsReadOnly(lines.Where(line => line.Passage is null || !excludedPassages.Contains(line.Passage)).ToArray());
        var source = new OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>>();
        foreach (var line in eligibleLines)
        {
            for (var i = 1; i < line.Points.Count; i++)
            {
                var a = identities[MaritimeNetwork.Identity(line.Points[i - 1])];
                var b = identities[MaritimeNetwork.Identity(line.Points[i])];
                var weight = GeographicDistance.Kilometers(coordinates[a], coordinates[b]);
                if (weight == 0)
                {
                    continue;
                }
                if (!source.ContainsKey(a))
                {
                    source.Add(a, new());
                }
                if (!source.ContainsKey(b))
                {
                    source.Add(b, new());
                }
                source[a][b] = new(weight, Array.AsReadOnly(new[] { coordinates[a] }));
                source[b][a] = new(weight, Array.AsReadOnly(new[] { coordinates[b] }));
            }
        }
        var compacted = MaritimeNetwork.Clone(source);
        foreach (var (node, originalEdges) in source)
        {
            if (originalEdges.Count != 2)
            {
                continue;
            }
            var edges = compacted[node].Keys.ToArray();
            if (edges.Length == 0)
            {
                continue;
            }
            foreach (var a in edges)
            {
                foreach (var b in edges)
                {
                    if (a == b)
                    {
                        continue;
                    }
                    var incoming = compacted[a][node];
                    var outgoing = compacted[node][b];
                    var weight = incoming.Weight + outgoing.Weight;
                    if (compacted[a].TryGetValue(b, out var existing) && existing.Weight <= weight)
                    {
                        continue;
                    }
                    compacted[a][b] = new(
                        weight,
                        Array.AsReadOnly(incoming.Points.Concat(outgoing.Points).ToArray())
                    );
                }
            }
            foreach (var neighbor in edges)
            {
                compacted[neighbor].Remove(node);
            }
            compacted.Remove(node);
        }
        return new(lines, eligibleLines, coordinates.ToArray(), identities, source, compacted, coastline);
    }
}
