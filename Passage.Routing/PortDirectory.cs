using System.Collections.Frozen;
using System.Text.Json;
using System.Text.RegularExpressions;
using Passage.Routing.Contracts;

namespace Passage.Routing;

// Index the embedded directory once, independently of the shoreline and network.
internal static partial class PortDirectory
{
    private static readonly Lazy<FrozenDictionary<string, GeoPoint>> Positions = new(Load);

    private static readonly Lazy<FrozenSet<GeoPoint>> WaterAnchors = new(() => Positions.Value.Values.ToFrozenSet());

    internal static bool IsWaterAnchor(GeoPoint point) => WaterAnchors.Value.Contains(point);

    internal static void WarmUp() => _ = Positions.Value;

    [GeneratedRegex(@"\A[A-Z]{2}[A-Z2-9]{3}\z")]
    private static partial Regex CodeFormat();

    internal static GeoPoint Resolve(string portCode)
    {
        ArgumentNullException.ThrowIfNull(portCode);
        if (!CodeFormat().IsMatch(portCode))
        {
            throw new ArgumentException("Expected a five-character uppercase UN/LOCODE such as AUSYD.", nameof(portCode));
        }
        return Positions.Value.TryGetValue(portCode, out var point)
            ? point
            : throw new KeyNotFoundException($"Port {portCode} is absent from the bundled directory.");
    }

    private static FrozenDictionary<string, GeoPoint> Load()
    {
        using var stream = RoutingData.Open("Passage.Routing.PortCoordinates");
        return Parse(stream);
    }

    internal static FrozenDictionary<string, GeoPoint> Parse(Stream stream)
    {
        using var document = JsonDocument.Parse(stream);
        var positions = new Dictionary<string, GeoPoint>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            var code = entry.Name;
            if (!CodeFormat().IsMatch(code) || !positions.TryAdd(code, RoutingData.ReadCoordinate(entry.Value)))
            {
                throw new InvalidDataException($"Invalid or duplicate port code {code}.");
            }
        }
        return positions.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
