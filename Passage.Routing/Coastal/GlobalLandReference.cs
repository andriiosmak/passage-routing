using Microsoft.Data.Sqlite;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Geometries.Utilities;
using NetTopologySuite.Operation.Union;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Passage.Routing.Coastal;

// Reads only polygons selected by the external SQLite R*Tree; the full database stays on disk.
internal sealed class GlobalLandReference
{
    // A chord query separates true land intersections from a 10 NM clearance shortfall.
    internal enum SegmentStatus
    {
        LandIntersection,
        ClearanceDeficient,
        CoveredClear,
        Unavailable
    }

    private const double CoverageNorth = 83.665;
    private const double BufferKilometersPerDegree = 110;
    private static readonly object Sync = new();
    private static GlobalLandReference? active;
    private static readonly Lazy<bool> NativeProvider = new(
        () =>
        {
            SQLitePCL.Batteries_V2.Init();
            return true;
        },
        LazyThreadSafetyMode.ExecutionAndPublication
    );
    private readonly string path;
    private Dictionary<long, Geometry>? searchPolygons;
    private Coastline? regionalWater;
    private bool requireStrictWater;
    private readonly Dictionary<(int West, int East, int South, int North), Geometry[]> searchWindows = [];
    private readonly ConditionalWeakTable<Geometry, IPreparedGeometry> preparedPolygons = new();
    private readonly Dictionary<(GeoPoint Start, GeoPoint End, double Clearance), bool> checkedChords = [];
    // Reuse complete inspections for final validation and diagnostics within this search only.
    private readonly Dictionary<(GeoPoint Start, GeoPoint End), (SegmentStatus Status, double LandOverlapKilometers)> landChecks = [];
    private int cachedBytes;

    internal GlobalLandReference(string path) => this.path = path;

    // Only used by a single route search. The shared reference never retains polygons.
    internal GlobalLandReference ForSearch(Coastline? coastline = null, bool strict = false) =>
        new(path) { searchPolygons = [], regionalWater = coastline, requireStrictWater = strict };

    internal static GlobalLandReference? Shared
    {
        get
        {
            lock (Sync) return active ??= CreateDefault();
        }
    }

    internal static void Register(string path, string digest)
    {
        lock (Sync)
        {
            if (active != null && active.path != path) throw new InvalidOperationException("Another shoreline is active.");
            active ??= CreateDefault(path, digest) ?? throw new InvalidDataException("Unsupported shoreline.");
        }
    }

    internal static GlobalLandReference? CreateDefault(string? verifiedPath = null, string? digest = null, string? baseDirectory = null)
    {
        var path = verifiedPath ?? Environment.GetEnvironmentVariable("PASSAGE_GLOBAL_LAND_INDEX_PATH");
        if (!string.IsNullOrWhiteSpace(path))
        {
            if (!File.Exists(path))
            {
                Console.Error.WriteLine($"OpenSeaClearance global reference unavailable: configured index was not found at {path}.");
                return null;
            }
        }
        else
        {
            path = FindDefaultPath(baseDirectory ?? AppContext.BaseDirectory);
        }
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Console.Error.WriteLine($"OpenSeaClearance global reference unavailable: index was not found at {path}.");
            return null;
        }
        try
        {
            if (digest is null)
            {
                // Verify the published sidecar once before trusting empty spatial queries.
                var manifestPath = path + ".manifest.json";
                if (!File.Exists(manifestPath))
                {
                    manifestPath = Path.Combine(Path.GetDirectoryName(path)!, "manifest.json");
                }
                using var manifest = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
                using var index = File.OpenRead(path);
                var expected = manifest.RootElement.GetProperty("index_sha256").GetString();
                if (!string.Equals(Convert.ToHexString(SHA256.HashData(index)), expected, StringComparison.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine("OpenSeaClearance global reference unavailable: index checksum mismatch.");
                    return null;
                }
            }
            using var connection = Open(path);
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT version.value
                FROM metadata version
                WHERE version.key = 'schema_version'
                  AND EXISTS (SELECT 1 FROM metadata WHERE key = 'feature_count' AND CAST(value AS INTEGER) > 0)
                  AND EXISTS (SELECT 1 FROM metadata WHERE key = 'coverage_extent' AND value = '-180,-90,180,83.665')
                  AND EXISTS (SELECT 1 FROM shape_bounds LIMIT 1)
                """;
            if (!string.Equals(command.ExecuteScalar() as string, "1", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("OpenSeaClearance global reference unavailable: unsupported schema or incomplete coverage metadata.");
                return null;
            }
            return new(path);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"OpenSeaClearance global reference unavailable: {exception.Message}");
            return null;
        }
    }

    internal static string FindDefaultPath(string baseDirectory)
    {
        var hostPath = Path.Combine(baseDirectory, "data", "open-sea", "2026-12-22", "land-index.sqlite");
        if (File.Exists(hostPath)) return hostPath;

        for (var directory = new DirectoryInfo(baseDirectory); directory is not null; directory = directory.Parent)
        {
            var projectPath = Path.Combine(directory.FullName, "Passage.Routing", "Network", "Data", "External", "land-polygons-split-4326", "2026-12-22", "land-index.sqlite");
            if (File.Exists(projectPath)) return projectPath;
            var movedLibraryPath = Path.Combine(directory.FullName, "Network", "Data", "External", "land-polygons-split-4326", "2026-12-22", "land-index.sqlite");
            if (File.Exists(movedLibraryPath)) return movedLibraryPath;
        }
        return hostPath;
    }

    internal SegmentStatus Check(GeoPoint start, GeoPoint end, double clearanceKilometers, CancellationToken token = default)
        => Inspect(start, end, clearanceKilometers, token, measureOverlap: false).Status;

    internal bool IsClear(GeoPoint start, GeoPoint end, double clearanceKilometers, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (searchPolygons is null) return CheckChord(start, end, clearanceKilometers, token);
        var key = (start, end, clearanceKilometers);
        if (checkedChords.TryGetValue(key, out var clear)) return clear;
        clear = CheckChord(start, end, clearanceKilometers, token);
        if (checkedChords.Count < 8192) checkedChords[key] = clear;
        return clear;
    }

    private static readonly Lazy<IPreparedGeometry[]> RiverWater = new(
        () => CoastalData.ReadRiverPolygons().Select(PreparedGeometryFactory.Prepare).ToArray()
    );

    private static bool CoveredByRiverWater(Geometry land, Geometry line)
    {
        Geometry? remaining = null;
        foreach (var water in RiverWater.Value)
        {
            if (!water.Geometry.EnvelopeInternal.Intersects(line.EnvelopeInternal)) continue;
            // A river mouth can touch the coastline at a single mapped boundary point.
            // Check that point against the original polygon before clipping the line.
            if (remaining is null && water.Covers(land.Intersection(line))) return true;
            remaining ??= line;
            if (water.Covers(remaining)) return true;
            if (water.Intersects(remaining)) remaining = remaining.Difference(water.Geometry);
            if (remaining.IsEmpty) return true;
        }
        return remaining is not null && !land.Intersects(remaining);
    }

    private bool CheckChord(GeoPoint start, GeoPoint end, double clearanceKilometers, CancellationToken token)
    {
        if (!Covers(start, end, clearanceKilometers)) return false;
        if (regionalWater is not null && start != end && !regionalWater.CanTravel(start, end)) return false;
        if (requireStrictWater && start != end && !StrictGeography.Shared.CanTravel(start, end, token)) return false;
        // Small overlapping query envelopes avoid reading the entire rectangular area around a
        // long diagonal. These chords follow the same longitude/latitude line as the route.
        var lon = Antimeridian.ShortestDelta(start.Longitude, end.Longitude);
        var lat = end.Latitude - start.Latitude;
        var count = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(lon), Math.Abs(lat))));
        var previous = start;
        for (var i = 1; i <= count; i++)
        {
            var fraction = (double)i / count;
            var next = i == count ? end : new GeoPoint(start.Latitude + lat * fraction, start.Longitude + lon * fraction);
            if (Inspect(previous, next, clearanceKilometers, token, measureOverlap: false, stopAtFirstViolation: true).Status !=
                SegmentStatus.CoveredClear) return false;
            previous = next;
        }
        return true;
    }

    internal (SegmentStatus Status, double LandOverlapKilometers) Inspect(
        GeoPoint start,
        GeoPoint end,
        double clearanceKilometers,
        CancellationToken token = default,
        bool measureOverlap = true,
        bool stopAtFirstViolation = false
    ) {
        token.ThrowIfCancellationRequested();
        if (searchPolygons is null || clearanceKilometers != 0 || !measureOverlap || stopAtFirstViolation)
        {
            return InspectUncached(start, end, clearanceKilometers, token, measureOverlap, stopAtFirstViolation);
        }
        var edge = (start, end);
        if (landChecks.TryGetValue(edge, out var cached)) return cached;
        var result = InspectUncached(start, end, clearanceKilometers, token, measureOverlap, stopAtFirstViolation);
        if (result.Status != SegmentStatus.Unavailable && landChecks.Count < 8192) landChecks.Add(edge, result);
        return result;
    }

    internal (SegmentStatus Status, double LandOverlapKilometers) InspectUncached(
        GeoPoint start,
        GeoPoint end,
        double clearanceKilometers,
        CancellationToken token,
        bool measureOverlap,
        bool stopAtFirstViolation
    ) {
        if (!Covers(start, end, clearanceKilometers)) return (SegmentStatus.Unavailable, 0);
        try
        {
            // The buffer uses the smallest longitude scale over the chord and its padding.
            // Slight radial padding also accounts for approximating the circular ends.
            var radiusLat = clearanceKilometers / BufferKilometersPerDegree;
            var maxLat = Math.Max(start.Latitude, end.Latitude) + radiusLat;
            var minLat = Math.Min(start.Latitude, end.Latitude) - radiusLat;
            var edgeLatitude = Math.Min(89.9, Math.Max(Math.Abs(minLat), Math.Abs(maxLat)));
            var scale = Math.Cos(edgeLatitude * Math.PI / 180);
            var radiusLon = radiusLat / scale;
            var delta = Antimeridian.ShortestDelta(start.Longitude, end.Longitude);
            var x1 = Antimeridian.Normalize(start.Longitude);
            var x2 = x1 + delta;
            var minLon = Math.Min(x1, x2) - radiusLon;
            var maxLon = Math.Max(x1, x2) + radiusLon;
            // Repeated coordinates form an invalid zero-length line. Prepared and raw polygons
            // must classify the same terminal consistently.
            Geometry line = x1 == x2 && start.Latitude == end.Latitude
                ? new Point(x1, start.Latitude)
                : new LineString([new Coordinate(x1, start.Latitude), new Coordinate(x2, end.Latitude)]);
            Geometry buffered = line;
            if (clearanceKilometers > 0)
            {
                var scaled = AffineTransformation.ScaleInstance(scale, 1).Transform(line);
                buffered = AffineTransformation.ScaleInstance(1 / scale, 1).Transform(scaled.Buffer(radiusLat, 10));
            }
            var clearanceDeficient = false;
            var landIntersection = false;
            var landIntersections = new List<Geometry>();
            using var connection = Open(path);
            foreach (var shift in new[] { -360d, 0d, 360d })
            {
                if (minLon + shift > 180 || maxLon + shift < -180) continue;
                var shiftedLine = shift == 0 ? line : AffineTransformation.TranslationInstance(shift, 0).Transform(line);
                var shiftedBuffer = shift != 0 && clearanceKilometers > 0
                    ? AffineTransformation.TranslationInstance(shift, 0).Transform(buffered)
                    : buffered;
                foreach (var polygon in NearbyPolygons(connection, minLon + shift, maxLon + shift, minLat, maxLat, token))
                {
                    token.ThrowIfCancellationRequested();
                    var prepared = searchPolygons is null ? null : preparedPolygons.GetValue(polygon, PreparedGeometryFactory.Prepare);
                    if (prepared?.Intersects(shiftedLine) ?? polygon.Intersects(shiftedLine))
                    {
                        // OSM coastline closes at river mouths. Require positive polygon coverage
                        // of the entire overlap before treating any inland reach as mapped water.
                        if (shift == 0 && clearanceKilometers == 0 && CoveredByRiverWater(polygon, line)) continue;
                        if (!measureOverlap) return (SegmentStatus.LandIntersection, 0);
                        landIntersection = true;
                        // Interior river legs are often wholly inside a single coastal polygon.
                        // Their intersection is exactly the leg, including its full length.
                        if (prepared?.Covers(shiftedLine) == true)
                        {
                            landIntersections.Add(line);
                            continue;
                        }
                        var intersection = polygon.Intersection(shiftedLine);
                        if (shift != 0) intersection = AffineTransformation.TranslationInstance(-shift, 0).Transform(intersection);
                        landIntersections.Add(intersection);
                    }
                    else if (!clearanceDeficient && clearanceKilometers > 0 &&
                        (prepared?.Intersects(shiftedBuffer) ?? polygon.Intersects(shiftedBuffer)))
                    {
                        if (stopAtFirstViolation) return (SegmentStatus.ClearanceDeficient, 0);
                        clearanceDeficient = true;
                    }
                }
            }
            var status = landIntersection ? SegmentStatus.LandIntersection :
                clearanceDeficient ? SegmentStatus.ClearanceDeficient : SegmentStatus.CoveredClear;
            var overlapKilometers = landIntersections.Count == 0 ? 0 :
                AffineTransformation.ScaleInstance(Math.Cos((start.Latitude + end.Latitude) * Math.PI / 360), 1)
                    .Transform(UnaryUnionOp.Union(landIntersections)).Length * 110.5;
            return (status, overlapKilometers);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return (SegmentStatus.Unavailable, 0);
        }
    }

    internal bool Covers(GeoPoint start, GeoPoint end) => Covers(start, end, StrictGeography.PreferredOffshoreClearanceKilometers);

    private static SqliteConnection Open(string path)
    {
        _ = NativeProvider.Value;
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Shared }.ToString());
        connection.Open();
        return connection;
    }

    private static bool Covers(GeoPoint a, GeoPoint b, double kilometers)
    {
        if (!double.IsFinite(a.Longitude) || !double.IsFinite(b.Longitude) || !double.IsFinite(kilometers) || kilometers < 0) return false;
        var buffer = kilometers / BufferKilometersPerDegree;
        return Math.Min(a.Latitude, b.Latitude) - buffer >= -90 && Math.Max(a.Latitude, b.Latitude) + buffer <= CoverageNorth;
    }

    private Geometry ReadSearchPolygon(SqliteDataReader reader)
    {
        var id = reader.GetInt64(0);
        if (searchPolygons?.TryGetValue(id, out var cached) == true) return cached;
        var record = reader.GetFieldValue<byte[]>(1);
        var polygon = ReadPolygon(record);
        if (searchPolygons is not null && record.Length <= 8_000_000 - cachedBytes)
        {
            searchPolygons.Add(id, polygon);
            cachedBytes += record.Length;
        }
        return polygon;
    }

    private IEnumerable<Geometry> NearbyPolygons(
        SqliteConnection connection,
        double west,
        double east,
        double south,
        double north,
        CancellationToken token
    ) {
        var reuseWindow = searchPolygons is not null && east - west < 0.7 && north - south < 0.7;
        if (!reuseWindow) return ReadPolygons(connection, west, east, south, north, token);
        const int divisions = 4;
        var key = ((int)Math.Floor(west * divisions), (int)Math.Ceiling(east * divisions),
            (int)Math.Floor(south * divisions), (int)Math.Ceiling(north * divisions));
        if (!searchWindows.TryGetValue(key, out var polygons))
        {
            polygons = ReadPolygons(
                connection,
                (double)key.Item1 / divisions,
                (double)key.Item2 / divisions,
                (double)key.Item3 / divisions,
                (double)key.Item4 / divisions,
                token
            ).ToArray();
            if (searchWindows.Count < 128 && polygons.Length < 256 && cachedBytes < 6_000_000) searchWindows[key] = polygons;
        }
        var exactBounds = new Envelope(west, east, south, north);
        return polygons.Where(polygon => polygon.EnvelopeInternal.Intersects(exactBounds));
    }

    private IEnumerable<Geometry> ReadPolygons(
        SqliteConnection connection,
        double west,
        double east,
        double south,
        double north,
        CancellationToken token
    ) {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT s.id, s.shape_record FROM shape_bounds b JOIN shapes s ON s.id=b.id WHERE b.min_lon <= $maxLon AND b.max_lon >= $minLon AND b.min_lat <= $maxLat AND b.max_lat >= $minLat";
        command.Parameters.AddWithValue("$minLon", west);
        command.Parameters.AddWithValue("$maxLon", east);
        command.Parameters.AddWithValue("$minLat", south);
        command.Parameters.AddWithValue("$maxLat", north);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            yield return ReadSearchPolygon(reader);
        }
    }

    internal static Geometry ReadPolygon(byte[] record)
    {
        var span = record.AsSpan();
        var shapeType = BinaryPrimitives.ReadInt32LittleEndian(span);
        if (shapeType is not (5 or 15 or 25)) throw new InvalidDataException("Unsupported indexed land shape.");
        var parts = BinaryPrimitives.ReadInt32LittleEndian(span[36..]);
        var points = BinaryPrimitives.ReadInt32LittleEndian(span[40..]);
        var offsetsAt = 44;
        var pointsAt = checked(offsetsAt + parts * 4);
        if (parts <= 0 || points <= 0 || pointsAt + points * 16 > span.Length) throw new InvalidDataException("Malformed indexed land polygon.");
        var rings = new List<LinearRing>(parts);
        var factory = new GeometryFactory();
        for (var part = 0; part < parts; part++)
        {
            var first = BinaryPrimitives.ReadInt32LittleEndian(span[(offsetsAt + part * 4)..]);
            var last = part + 1 < parts ? BinaryPrimitives.ReadInt32LittleEndian(span[(offsetsAt + (part + 1) * 4)..]) : points;
            var coordinates = new Coordinate[last - first];
            for (var i = first; i < last; i++)
            {
                var offset = pointsAt + i * 16;
                coordinates[i - first] = new(BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(span[offset..])), BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(span[(offset + 8)..])));
            }
            rings.Add(factory.CreateLinearRing(coordinates));
        }
        // Shapefile ring winding is clockwise for shells and counter-clockwise for holes.
        var shells = rings.Where(ring => SignedArea(ring.Coordinates) < 0).ToList();
        var holes = rings.Where(ring => SignedArea(ring.Coordinates) >= 0).ToList();
        if (shells.Count == 0) shells.AddRange(holes);
        var polygons = shells.Select(shell => factory.CreatePolygon(shell)).ToArray();
        foreach (var hole in holes)
        {
            if (polygons.Any(polygon => polygon.ExteriorRing.EqualsTopologically(hole))) continue;
            var owner = polygons.Where(polygon => polygon.Covers(hole.InteriorPoint)).OrderBy(polygon => polygon.Area).FirstOrDefault();
            if (owner is not null)
            {
                var index = Array.IndexOf(polygons, owner);
                polygons[index] = factory.CreatePolygon((LinearRing)owner.ExteriorRing, owner.InteriorRings.Cast<LinearRing>().Append(hole).ToArray());
            }
        }
        return polygons.Length == 1 ? polygons[0] : factory.CreateMultiPolygon(polygons);
    }

    private static double SignedArea(Coordinate[] coordinates)
    {
        double area = 0;
        for (var i = 0; i < coordinates.Length - 1; i++) area += coordinates[i].X * coordinates[i + 1].Y - coordinates[i + 1].X * coordinates[i].Y;
        return area / 2;
    }
}
