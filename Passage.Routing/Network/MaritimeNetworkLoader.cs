using System.Text.Json;
using System.IO.Compression;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;

namespace Passage.Routing.Network;

// Validates the bundled GeoJSON before constructing the immutable maritime network.
internal static class MaritimeNetworkLoader
{
    private static readonly Lazy<MaritimeNetwork> Default = new(LoadBundled);

    internal static MaritimeNetwork LoadDefault() => Default.Value;

    private static MaritimeNetwork LoadBundled()
    {
        using var stream = RoutingData.Open("Passage.Routing.MaritimeNetwork");
        using var compressed = new GZipStream(stream, CompressionMode.Decompress);
        return Load(compressed, coastalRouting: true, bundled: true);
    }

    internal static MaritimeNetwork Load(Stream stream, bool coastalRouting = false, bool bundled = false)
    {
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.GetProperty("type").GetString() != "FeatureCollection")
        {
            throw new InvalidDataException("Invalid maritime network collection.");
        }
        var lines = new List<NetworkLine>();
        foreach (var feature in root.GetProperty("features").EnumerateArray())
        {
            var geometry = feature.GetProperty("geometry");
            if (geometry.GetProperty("type").GetString() != "LineString")
            {
                throw new InvalidDataException("Invalid maritime network geometry.");
            }
            // The pinned dataset contains an unwrapped 180.755 longitude; preserve its topology.
            var points = RoutingData.ReadLineCoordinates(geometry.GetProperty("coordinates"), allowUnwrappedLongitude: true);
            string? passage = null;
            if (feature.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object
                && properties.TryGetProperty("pass", out var label))
            {
                passage = label.GetString();
            }
            lines.Add(new(Array.AsReadOnly(points), passage));
        }
        if (lines.Count == 0)
        {
            throw new InvalidDataException("The maritime network is empty.");
        }
        if (bundled)
        {
            NetworkCorrections.ApplyBundled(lines);
        }
        return MaritimeGraphBuilder.Build(
            lines.AsReadOnly(),
            coastalRouting ? Coastline.LoadDefault(lines) : null
        );
    }

}
