using Microsoft.Data.Sqlite;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Geometries.Utilities;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Union;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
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
    // Limits apply to one search. Shape bytes count encoded records, excluding prepared indexes.
    private const int MaxShapeBytes = 16_000_000;
    private const int MaxSearchPolygons = 16384;
    private const int MaxSearchWindows = 512;
    private const int MaxCheckedChords = 8192;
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
    internal int CachedPolygonCount => searchPolygons?.Count ?? 0;
    private int cacheGeneration;

    private string? verifiedDigest;
    internal string? VerifiedDigest => verifiedDigest?.ToLowerInvariant();
    internal GlobalLandReference(string path) => this.path = Path.GetFullPath(path);

    // Only used by a single route search. The shared reference never retains polygons.
    internal GlobalLandReference ForSearch(Coastline? coastline = null, bool strict = false) =>
        new(path) { searchPolygons = [], regionalWater = coastline, requireStrictWater = strict, verifiedDigest = verifiedDigest };


    private static readonly Registry ProcessIndex = new();
    internal static GlobalLandReference? Shared => ProcessIndex.Shared;
    internal static void Register(string path, string digest) => ProcessIndex.Register(path, digest);

    // Services snapshot a verified reference. Index registration can be tested in isolation.
    internal sealed class Registry(Func<GlobalLandReference?>? probe = null)
    {
        private readonly object sync = new();
        private GlobalLandReference? active;
        private long retryAfter = long.MinValue;
        private string? failedOverride;

        internal GlobalLandReference? Shared
        {
            get
            {
                lock (sync)
                {
                    if (active is not null) return active;
                    var configured = Environment.GetEnvironmentVariable("PASSAGE_GLOBAL_LAND_INDEX_PATH");
                    if (configured == failedOverride && Environment.TickCount64 < retryAfter) return null;
                    active = probe is null ? CreateDefault() : probe();
                    failedOverride = configured;
                    retryAfter = Environment.TickCount64 + 30_000;
                    return active;
                }
            }
        }

        internal void Register(string path, string digest)
        {
            lock (sync)
            {
                if (active is not null)
                {
                    if (!string.Equals(active.verifiedDigest, digest, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Another shoreline digest is active.");
                    if (active.path == Path.GetFullPath(path)) return;
                }
                active = CreateDefault(path, digest) ?? throw new InvalidDataException("Unsupported shoreline.");
            }
        }
    }

    internal static GlobalLandReference? CreateDefault(string? verifiedPath = null, string? digest = null, string? baseDirectory = null)
    {
        var path = verifiedPath ?? Environment.GetEnvironmentVariable("PASSAGE_GLOBAL_LAND_INDEX_PATH");
        if (!string.IsNullOrWhiteSpace(path))
        {
            if (!File.Exists(path))
            {
                OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance global reference unavailable: configured index was not found at {path}.");
                return null;
            }
        }
        else
        {
            path = FindDefaultPath(baseDirectory ?? AppContext.BaseDirectory);
        }
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance global reference unavailable: index was not found at {path}.");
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
                digest = Convert.ToHexString(SHA256.HashData(index));
                if (!string.Equals(digest, expected, StringComparison.OrdinalIgnoreCase))
                {
                    OpenSeaClearanceDiagnostics.Trace("OpenSeaClearance global reference unavailable: index checksum mismatch.");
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
                OpenSeaClearanceDiagnostics.Trace("OpenSeaClearance global reference unavailable: unsupported schema or incomplete coverage metadata.");
                return null;
            }
            return new(path) { verifiedDigest = digest };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SqliteException
            or JsonException or InvalidDataException or KeyNotFoundException)
        {
            OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance global reference unavailable: {exception.Message}");
            return null;
        }
    }

    internal static string FindDefaultPath(string baseDirectory)
    {
        var hostPath = Path.Combine(baseDirectory, "data", "open-sea", ShorelineCache.Version, "land-index.sqlite");
        if (File.Exists(hostPath)) return hostPath;

        for (var directory = new DirectoryInfo(baseDirectory); directory is not null; directory = directory.Parent)
        {
            var projectPath = Path.Combine(directory.FullName, "Passage.Routing", "Network", "Data", "External", "land-polygons-split-4326", ShorelineCache.Version, "land-index.sqlite");
            if (File.Exists(projectPath)) return projectPath;
            var movedLibraryPath = Path.Combine(directory.FullName, "Network", "Data", "External", "land-polygons-split-4326", ShorelineCache.Version, "land-index.sqlite");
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
        if (checkedChords.Count >= MaxCheckedChords) checkedChords.Clear();
        checkedChords[key] = clear;
        return clear;
    }

    private static readonly Lazy<STRtree<IPreparedGeometry>> RiverWater = new(() =>
    {
        var index = new STRtree<IPreparedGeometry>();
        foreach (var polygon in CoastalData.ReadRiverPolygons())
        {
            index.Insert(polygon.EnvelopeInternal, PreparedGeometryFactory.Prepare(polygon));
        }
        index.Build();
        return index;
    });

    private static bool CoveredByRiverWater(Geometry land, Geometry line)
    {
        Geometry? remaining = null;
        foreach (var water in RiverWater.Value.Query(line.EnvelopeInternal))
        {
            if (!water.Intersects(line)) continue;
            // A river mouth can touch the coastline at a single mapped boundary point.
            // Check that point against the original polygon before clipping the line.
            if (water.Covers(remaining ?? line)) return true;
            if (remaining is null && water.Covers(land.Intersection(line))) return true;
            remaining ??= line;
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
        if (searchPolygons is null || clearanceKilometers != 0)
        {
            return InspectUncached(start, end, clearanceKilometers, token, measureOverlap, stopAtFirstViolation);
        }
        var edge = (start, end);
        if (landChecks.TryGetValue(edge, out var cached)) return cached;
        var result = InspectUncached(start, end, clearanceKilometers, token, measureOverlap, stopAtFirstViolation);
        // A short-circuit hit has no measured overlap and cannot answer a later diagnostic query.
        if ((result.Status == SegmentStatus.CoveredClear || (measureOverlap && !stopAtFirstViolation &&
            result.Status == SegmentStatus.LandIntersection)) && landChecks.Count < 8192) landChecks.Add(edge, result);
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
            // Empty shoreline queries need no clearance geometry.
            Geometry? buffered = null;
            var clearanceDeficient = false;
            var landIntersection = false;
            var landIntersections = new List<Geometry>();
            // A hit in every spatial window needs no native handle. Share one read-only
            // connection across cache misses on both sides of the antimeridian.
            using var connection = new InspectionConnection(path);
            for (var shift = -360d; shift <= 360d; shift += 360d)
            {
                if (minLon + shift > 180 || maxLon + shift < -180) continue;
                var shiftedLine = shift == 0 ? line : AffineTransformation.TranslationInstance(shift, 0).Transform(line);
                Geometry? shiftedBuffer = null;
                // Long diagonal chords can enclose entire coastlines in their bounding box.
                // Query overlapping padded sub-envelopes, then test each shape against the original chord.
                var candidates = Math.Min(Math.Abs(delta), Math.Abs(end.Latitude - start.Latitude)) > 1
                    ? ChordPolygons(connection.Value, shiftedLine, radiusLon, radiusLat, token)
                    : NearbyPolygons(connection, minLon + shift, maxLon + shift, minLat, maxLat, token);
                foreach (var polygon in candidates)
                {
                    token.ThrowIfCancellationRequested();
                    if (shiftedBuffer is null && clearanceKilometers > 0)
                    {
                        if (buffered is null)
                        {
                            var scaled = AffineTransformation.ScaleInstance(scale, 1).Transform(line);
                            buffered = AffineTransformation.ScaleInstance(1 / scale, 1).Transform(scaled.Buffer(radiusLat, 10));
                        }
                        shiftedBuffer = shift == 0 ? buffered : AffineTransformation.TranslationInstance(shift, 0).Transform(buffered);
                    }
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
                        (prepared?.Intersects(shiftedBuffer!) ?? polygon.Intersects(shiftedBuffer!)))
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
        catch (Exception error) when (error is SqliteException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            OpenSeaClearanceDiagnostics.Record("inspection-failed", details: error.GetType().Name);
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
        if (searchPolygons is null) return polygon;
        // On a long voyage the active shoreline moves out of the first cached region.
        // Drop the windows together with their shapes to keep the same per-search limits.
        if (searchPolygons.Count >= MaxSearchPolygons || record.Length > MaxShapeBytes - cachedBytes)
        {
            searchWindows.Clear();
            searchPolygons.Clear();
            cachedBytes = 0;
            cacheGeneration++;
        }
        if (record.Length <= MaxShapeBytes)
        {
            searchPolygons.Add(id, polygon);
            cachedBytes += record.Length;
        }
        return polygon;
    }

    private sealed class InspectionConnection(string path) : IDisposable
    {
        private SqliteConnection? active;
        internal SqliteConnection Value => active ??= Open(path);
        public void Dispose() => active?.Dispose();
    }

    private IEnumerable<Geometry> NearbyPolygons(
        InspectionConnection connection,
        double west,
        double east,
        double south,
        double north,
        CancellationToken token
    ) {
        var reuseWindow = searchPolygons is not null && east - west < 0.7 && north - south < 0.7;
        if (!reuseWindow) return ReadPolygons(connection.Value, west, east, south, north, token);
        const int divisions = 4;
        var key = ((int)Math.Floor(west * divisions), (int)Math.Ceiling(east * divisions),
            (int)Math.Floor(south * divisions), (int)Math.Ceiling(north * divisions));
        if (!searchWindows.TryGetValue(key, out var polygons))
        {
            var generation = cacheGeneration;
            polygons = ReadPolygons(
                connection.Value,
                (double)key.Item1 / divisions,
                (double)key.Item2 / divisions,
                (double)key.Item3 / divisions,
                (double)key.Item4 / divisions,
                token
            ).ToArray();
            // A query that spans generations can retain shapes outside the byte budget.
            if (searchWindows.Count >= MaxSearchWindows) searchWindows.Clear();
            if (generation == cacheGeneration && polygons.Length < 256)
            {
                searchWindows[key] = polygons;
            }
        }
        var exactBounds = new Envelope(west, east, south, north);
        return polygons.Where(polygon => polygon.EnvelopeInternal.Intersects(exactBounds));
    }

    private IEnumerable<Geometry> ChordPolygons(
        SqliteConnection connection, Geometry line, double paddingX, double paddingY, CancellationToken token
    ) {
        var first = line.Coordinate;
        var last = line.Coordinates[^1];
        var count = (int)Math.Ceiling(Math.Max(Math.Abs(last.X - first.X), Math.Abs(last.Y - first.Y)));
        var seen = new HashSet<long>();
        var x = first.X;
        var y = first.Y;
        for (var i = 1; i <= count; i++)
        {
            token.ThrowIfCancellationRequested();
            var nextX = i == count ? last.X : first.X + (last.X - first.X) * i / count;
            var nextY = i == count ? last.Y : first.Y + (last.Y - first.Y) * i / count;
            foreach (var polygon in ReadPolygons(connection,
                Math.Min(x, nextX) - paddingX, Math.Max(x, nextX) + paddingX,
                Math.Min(y, nextY) - paddingY, Math.Max(y, nextY) + paddingY, token, seen))
                yield return polygon;
            x = nextX;
            y = nextY;
        }
    }

    private IEnumerable<Geometry> ReadPolygons(
        SqliteConnection connection,
        double west,
        double east,
        double south,
        double north,
        CancellationToken token, HashSet<long>? seen = null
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
            if (seen is null || seen.Add(reader.GetInt64(0))) yield return ReadSearchPolygon(reader);
        }
    }

    internal static Geometry ReadPolygon(byte[] record) => ShorelinePolygonReader.ReadPolygon(record);

}
