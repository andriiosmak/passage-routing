using System.Text.Json;
using NetTopologySuite.Geometries;
using Passage.Routing.Approaches;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;

namespace Passage.Routing.Coastal;

// Composes the shared geographic layers from embedded data with explicit land and water roles.
internal static class CoastalData
{
    private static readonly GeometryFactory Factory = new();
    private static readonly Lazy<GeographicLayers> Default = new(Load);
    private static GeographicLayers Layers => Default.Value;

    // A regional layer applies only inside its declared verified spatial window.
    internal sealed record GeographicWindow(Envelope Bounds, string Resource, bool AdaptiveClearance);

    // Resource roles remain distinct so port-route allowances cannot leak into strict validation.
    private sealed record GeographicLayers(
        string BaseLand,
        GeographicWindow[] LandReplacements,
        GeographicWindow[] ShortcutValidationRegions,
        string[] RegionalLand,
        string[] PortLand,
        string[] MappedWater,
        string[] RiverPolygons,
        GeoPoint[][] StructureOutlines,
        string[] StructureLand,
        IReadOnlyDictionary<string, double> CanalBuffers,
        double RiverCorridorBuffer
    );

    private static GeographicLayers Load()
    {
        using var stream = RoutingData.Open("Passage.Routing.GeographicLayers");
        using var document = JsonDocument.Parse(stream);
        var data = document.RootElement;
        var replacements = data.GetProperty("landReplacements").EnumerateArray().Select(ReadWindow).ToArray();
        var outlines = data.GetProperty("structureOutlines").EnumerateArray()
            .Select(item => RoutingData.ReadLineCoordinates(item.GetProperty("points"))).ToArray();
        var canals = data.GetProperty("canalBuffers").EnumerateObject()
            .ToDictionary(item => item.Name, item => ReadPositiveBuffer(item.Value), StringComparer.Ordinal);
        return new(
            data.GetProperty("baseLand").GetString()!,
            replacements,
            data.GetProperty("shortcutValidationRegions").EnumerateArray().Select(ReadWindow).ToArray(),
            ReadResources(data, "regionalLand"),
            ReadResources(data, "portLand"),
            ReadResources(data, "mappedWater"),
            ReadResources(data, "riverPolygons"),
            outlines,
            ReadResources(data, "structureLand"),
            canals,
            ReadPositiveBuffer(data.GetProperty("riverCorridorBuffer"))
        );
    }

    // Shared only before policy-specific overlays. Consumers prepare read-only indexes
    // or obtain new geometries from Difference/Buffer. Never edit coordinates in place.
    private static readonly Lazy<IReadOnlyList<Geometry>> BaseLand = new(
        () => Array.AsReadOnly(ClipBaseLand().ToArray()));

    internal static IEnumerable<Geometry> ReadBaseLand() => BaseLand.Value;

    private static IEnumerable<Geometry> ClipBaseLand()
    {
        // Clip each continental polygon once. Later, more detailed windows still take
        // precedence over earlier resources wherever their verified bounds overlap.
        var windows = Layers.LandReplacements;
        foreach (var part in RoutingData.PolygonParts(RoutingData.ReadGeometry(Layers.BaseLand)))
        {
            foreach (var piece in ClipLand(part, windows, 0))
            {
                yield return piece;
            }
        }
        for (var i = 0; i < windows.Length; i++)
        {
            foreach (var part in RoutingData.PolygonParts(RoutingData.ReadGeometry(windows[i].Resource)))
            {
                foreach (var piece in ClipLand(part, windows, i + 1))
                {
                    yield return piece;
                }
            }
        }
    }

    internal static IEnumerable<(Envelope Bounds, Geometry Land)> ReadShortcutValidationRegions() => Layers.ShortcutValidationRegions
        .Select(region => (region.Bounds, RoutingData.ReadGeometry(region.Resource)));

    internal static IEnumerable<Envelope> ReadAdaptiveClearanceRegions() => Layers.ShortcutValidationRegions
        .Where(region => region.AdaptiveClearance)
        .Select(region => region.Bounds);

    internal static IEnumerable<Geometry> ReadRegionalLand() => Layers.RegionalLand.Select(RoutingData.ReadGeometry);

    internal static IEnumerable<Geometry> ReadPortLand() => ReadPolygons(Layers.PortLand);

    internal static IEnumerable<Geometry> ReadHarbourStructures() => Layers.StructureOutlines
        .Select(outline => (Geometry)Factory.CreatePolygon(outline.Append(outline[0]).Select(Coordinate).ToArray()))
        .Concat(ReadPolygons(Layers.StructureLand));

    // Detailed water polygons only. Exclude synthetic guide buffers from land checks.
    internal static IEnumerable<Geometry> ReadRiverPolygons() => ReadPolygons(Layers.RiverPolygons);

    internal static IEnumerable<Geometry> ReadMappedWater() => ReadPolygons(Layers.MappedWater)
        .Concat(PortApproachCatalog.RiverApproaches.Select(points => Factory.CreateLineString(points.Select(Coordinate).ToArray()).Buffer(Layers.RiverCorridorBuffer)));

    internal static IEnumerable<Geometry> ReadCanalCorridors(IEnumerable<NetworkLine> lines)
    {
        foreach (var line in lines)
        {
            if (line.Passage is not null && Layers.CanalBuffers.TryGetValue(line.Passage, out var buffer))
            {
                yield return Factory.CreateLineString(line.Points.Select(Coordinate).ToArray()).Buffer(buffer);
            }
        }
    }

    private static IEnumerable<Geometry> ClipLand(Geometry part, GeographicWindow[] windows, int first)
    {
        List<Geometry>? cuts = null;
        var envelope = part.EnvelopeInternal;
        for (var i = first; i < windows.Length; i++)
        {
            var bounds = windows[i].Bounds;
            if (!bounds.Intersects(envelope))
            {
                continue;
            }
            if (bounds.Covers(envelope))
            {
                yield break;
            }
            cuts ??= [];
            cuts.Add(Factory.ToGeometry(bounds));
        }
        if (cuts is null)
        {
            yield return part;
            yield break;
        }
        var polygon = part.IsValid ? part : part.Buffer(0);
        var mask = cuts.Count == 1 ? cuts[0] : Factory.BuildGeometry(cuts).Union();
        foreach (var piece in RoutingData.PolygonParts(polygon.Difference(mask)))
        {
            yield return piece;
        }
    }

    internal static GeographicWindow ReadWindow(JsonElement replacement)
    {
        var bounds = replacement.GetProperty("bounds").EnumerateArray().Select(value => value.GetDouble()).ToArray();
        if (bounds.Length != 4 || bounds.Any(value => !double.IsFinite(value)) ||
            bounds[0] < -180 || bounds[2] > 180 || bounds[1] < -90 || bounds[3] > 90 ||
            bounds[0] >= bounds[2] || bounds[1] >= bounds[3])
        {
            throw new InvalidDataException("Invalid geographic window bounds.");
        }
        return new(
            new Envelope(bounds[0], bounds[2], bounds[1], bounds[3]),
            replacement.GetProperty("resource").GetString()!,
            replacement.TryGetProperty("adaptiveClearance", out var adaptive) && adaptive.GetBoolean()
        );
    }

    internal static double ReadPositiveBuffer(JsonElement value)
    {
        var buffer = value.GetDouble();
        return double.IsFinite(buffer) && buffer > 0 ? buffer : throw new InvalidDataException("Invalid geographic corridor buffer.");
    }

    private static string[] ReadResources(JsonElement data, string property) =>
        data.GetProperty(property).EnumerateArray().Select(item => item.GetString()!).ToArray();

    private static IEnumerable<Geometry> ReadPolygons(IEnumerable<string> resources) =>
        resources.SelectMany(name => RoutingData.PolygonParts(RoutingData.ReadGeometry(name)));

    private static Coordinate Coordinate(GeoPoint point) => new(
        point.Longitude is >= -180 and <= 180 ? point.Longitude : Antimeridian.Normalize(point.Longitude),
        point.Latitude
    );
}
