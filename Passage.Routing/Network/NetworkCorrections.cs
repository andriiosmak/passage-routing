using System.Collections.Frozen;
using System.Text.Json;
using Passage.Routing.Contracts;

namespace Passage.Routing.Network;

// Applies ordered, data-defined repairs to the bundled source graph before building its indexes.
internal static class NetworkCorrections
{
    private static readonly Lazy<NetworkDefinition> Default = new(LoadDefinition);

    // The source graph corrections and passage exclusions share the same pinned network data.
    internal sealed record NetworkDefinition(JsonElement Corrections, IReadOnlySet<string> ExcludedPassages);

    private static NetworkDefinition LoadDefinition()
    {
        using var stream = RoutingData.Open("Passage.Routing.NetworkCorrections");
        using var document = JsonDocument.Parse(stream);
        return ReadDefinition(document.RootElement);
    }

    internal static NetworkDefinition ReadDefinition(JsonElement data)
    {
        var excluded = data.GetProperty("excludedPassages").EnumerateArray()
            .Select(value => value.GetString() ?? throw new InvalidDataException("Invalid excluded network passage."))
            .ToFrozenSet(StringComparer.Ordinal);
        return new(data.GetProperty("corrections").Clone(), excluded);
    }

    internal static IReadOnlySet<string> ExcludedPassages => Default.Value.ExcludedPassages;

    internal static void ApplyBundled(List<NetworkLine> lines) => Apply(lines, Default.Value.Corrections);

    internal static void Apply(List<NetworkLine> lines, JsonElement corrections)
    {
        foreach (var correction in corrections.EnumerateArray())
        {
            switch (correction.GetProperty("operation").GetString())
            {
                case "replace":
                    Replace(lines, correction);
                    break;
                case "removeLine":
                    var removed = RoutingData.ReadLineCoordinates(correction.GetProperty("before"));
                    if (lines.RemoveAll(line => line.Points.SequenceEqual(removed)) == 0)
                    {
                        throw InvalidTarget(correction);
                    }
                    break;
                case "moveJunction":
                    MoveJunction(lines, correction);
                    break;
                case "replacePassage":
                    var passage = correction.GetProperty("passage").GetString();
                    if (string.IsNullOrWhiteSpace(passage) || lines.RemoveAll(line => line.Passage == passage) == 0)
                    {
                        throw InvalidTarget(correction);
                    }
                    lines.Add(new(ReadReplacement(correction), passage));
                    break;
                case "addLine":
                    var label = correction.TryGetProperty("passage", out var name) ? name.GetString() : null;
                    if (label is not null && string.IsNullOrWhiteSpace(label)) throw InvalidTarget(correction);
                    lines.Add(new(ReadReplacement(correction), label));
                    break;
                default:
                    throw new InvalidDataException("Unknown routing network correction operation.");
            }
        }
    }

    private static void Replace(List<NetworkLine> lines, JsonElement correction)
    {
        var replacement = ReadReplacement(correction);
        int index;
        int offset;
        int count;
        if (correction.TryGetProperty("passage", out var label))
        {
            index = lines.FindIndex(line => line.Passage == label.GetString());
            if (index < 0)
            {
                throw InvalidTarget(correction);
            }
            offset = 0;
            count = lines[index].Points.Count;
        }
        else
        {
            var before = RoutingData.ReadLineCoordinates(correction.GetProperty("before"));
            var whole = correction.TryGetProperty("wholeLine", out var wholeLine) && wholeLine.GetBoolean();
            index = lines.FindIndex(line => whole ? line.Points.SequenceEqual(before) : FindSegment(line.Points, before) >= 0);
            if (index < 0)
            {
                throw InvalidTarget(correction);
            }
            offset = whole ? 0 : FindSegment(lines[index].Points, before);
            count = before.Length;
        }
        var original = lines[index];
        if (replacement[0] != original.Points[offset] || replacement[^1] != original.Points[offset + count - 1])
        {
            throw new InvalidDataException("Network corrections must preserve the replaced segment's junctions.");
        }
        var points = original.Points.Take(offset).Concat(replacement).Concat(original.Points.Skip(offset + count)).ToArray();
        lines[index] = original with { Points = Array.AsReadOnly(points) };
    }

    private static int FindSegment(IReadOnlyList<GeoPoint> points, IReadOnlyList<GeoPoint> segment)
    {
        for (var i = 0; i <= points.Count - segment.Count; i++)
        {
            if (points[i] == segment[0] && points.Skip(i).Take(segment.Count).SequenceEqual(segment))
            {
                return i;
            }
        }
        return -1;
    }

    private static void MoveJunction(List<NetworkLine> lines, JsonElement correction)
    {
        var from = RoutingData.ReadCoordinate(correction.GetProperty("from"));
        var to = RoutingData.ReadCoordinate(correction.GetProperty("to"));
        var found = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Points.Contains(from))
            {
                lines[i] = line with { Points = Array.AsReadOnly(line.Points.Select(point => point == from ? to : point).ToArray()) };
                found = true;
            }
        }
        if (!found)
        {
            throw InvalidTarget(correction);
        }
    }

    private static IReadOnlyList<GeoPoint> ReadReplacement(JsonElement correction)
    {
        if (!correction.TryGetProperty("resource", out var resource))
        {
            return Array.AsReadOnly(RoutingData.ReadLineCoordinates(correction.GetProperty("points")));
        }
        using var stream = RoutingData.Open(resource.GetString()!);
        using var document = JsonDocument.Parse(stream);
        return Array.AsReadOnly(RoutingData.ReadLineCoordinates(document.RootElement.GetProperty("geometry").GetProperty("coordinates")));
    }

    private static InvalidDataException InvalidTarget(JsonElement correction) =>
        new($"Network correction target is missing or invalid: {correction.GetProperty("description").GetString()}");
}
