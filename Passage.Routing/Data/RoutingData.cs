using System.Text.Json;
using Passage.Routing.Contracts;
using System.IO.Compression;
using System.Security.Cryptography;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;

namespace Passage.Routing;

// Owns the embedded dataset identity and resource loading shared by the geography policies.
public static class RoutingData
{
    private static readonly Lazy<string> ManifestVersion = new(ReadManifestVersion);

    private static string ReadManifestVersion()
    {
        using var stream = Open("Passage.Routing.AssetManifest");
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    // Identifies the exact manifest of bundled geographic assets.
    public static string Version => ManifestVersion.Value;

    // Identifies the compiled routing engine independently of the embedded data manifest.
    public static string EngineVersion => "mvid:" + typeof(RoutingData).Module.ModuleVersionId.ToString("D");

    internal static Stream Open(string name) =>
        typeof(RoutingData).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"The embedded routing resource {name} is missing.");

    internal static IEnumerable<string> ResourceNames(string prefix) => typeof(RoutingData).Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
        .Order(StringComparer.Ordinal);

    internal static GeoPoint[] ReadLineCoordinates(JsonElement coordinates, bool allowUnwrappedLongitude = false)
    {
        if (coordinates.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Invalid routing coordinate collection.");
        }
        var points = new List<GeoPoint>();
        foreach (var coordinate in coordinates.EnumerateArray())
        {
            points.Add(ReadCoordinate(coordinate, allowUnwrappedLongitude));
        }
        if (points.Count < 2)
        {
            throw new InvalidDataException("A routing line requires two coordinates.");
        }
        return points.ToArray();
    }

    internal static GeoPoint ReadCoordinate(JsonElement coordinate, bool allowUnwrappedLongitude = false)
    {
        if (coordinate.ValueKind != JsonValueKind.Array || coordinate.GetArrayLength() != 2 ||
            coordinate[0].ValueKind != JsonValueKind.Number || coordinate[1].ValueKind != JsonValueKind.Number)
        {
            throw new InvalidDataException("Invalid routing coordinate dimensions.");
        }
        var point = new GeoPoint(coordinate[1].GetDouble(), coordinate[0].GetDouble());
        if (!double.IsFinite(point.Latitude) || !double.IsFinite(point.Longitude) ||
            point.Latitude is < -90 or > 90 ||
            (!allowUnwrappedLongitude && point.Longitude is < -180 or > 180))
        {
            throw new InvalidDataException("Invalid routing coordinate.");
        }
        return point;
    }

    internal static IEnumerable<Geometry> PolygonParts(Geometry geometry)
    {
        if (geometry is Polygon)
        {
            yield return geometry;
        }
        else if (geometry is GeometryCollection)
        {
            for (var index = 0; index < geometry.NumGeometries; index++)
            {
                foreach (var polygon in PolygonParts(geometry.GetGeometryN(index)))
                {
                    yield return polygon;
                }
            }
        }
        else
        {
            throw new InvalidDataException("Coastline data must contain polygons.");
        }
    }

    internal static Geometry ReadGeometry(string name)
    {
        using var resource = Open(name);
        using var compressed = new GZipStream(resource, CompressionMode.Decompress);
        // WKBReader needs a length-bearing stream; retain one buffer without cloning its contents.
        using var buffer = new MemoryStream();
        compressed.CopyTo(buffer);
        buffer.Position = 0;
        return new WKBReader().Read(buffer);
    }

}
