using Microsoft.Data.Sqlite;
using Passage.Routing;
using Passage.Routing.Approaches;
using Passage.Routing.Algorithms;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using System.Buffers.Binary;
using Xunit;

namespace Passage.Routing.Tests;

// Exercises the external reference index's status and longitude seam behavior without production data.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Geography")]
public sealed class GlobalLandReferenceTests
{
    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Small_offshore_rocks_keep_their_winding_far_from_the_origin()
    {
        // A tiny Baltic skerry used to invalidate every index query that included its tile.
        var shape = new byte[48 + 4 * 16];
        BinaryPrimitives.WriteInt32LittleEndian(shape, 5);
        BinaryPrimitives.WriteInt32LittleEndian(shape.AsSpan(36), 1);
        BinaryPrimitives.WriteInt32LittleEndian(shape.AsSpan(40), 4);
        (double X, double Y)[] ring = [(19.00098514720559, 59.839088255845674), (19.0009849, 59.8390884), (19.00098514720559, 59.83908893061806), (19.00098514720559, 59.839088255845674)];
        for (var i = 0; i < ring.Length; i++)
        {
            BinaryPrimitives.WriteDoubleLittleEndian(shape.AsSpan(48 + i * 16), ring[i].X);
            BinaryPrimitives.WriteDoubleLittleEndian(shape.AsSpan(56 + i * 16), ring[i].Y);
        }
        Assert.True(GlobalLandReference.ReadPolygon(shape).Area > 0);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Long_chord_queries_count_boundary_islands_once_and_preserve_clearance()
    {
        using var index = TestIndex.Create([Rectangle(4.9, 4.9, 5.1, 5.1)]);
        var search = new GlobalLandReference(index.Path).ForSearch();
        var crossing = search.Inspect(new(0, 0), new(10, 10), 0);
        var local = search.Inspect(new(4.5, 4.5), new(5.5, 5.5), 0);
        Assert.Equal(GlobalLandReference.SegmentStatus.LandIntersection, crossing.Status);
        Assert.Equal(local.LandOverlapKilometers, crossing.LandOverlapKilometers, 6);
        Assert.Equal(GlobalLandReference.SegmentStatus.ClearanceDeficient,
            search.Check(new(0.21, 0), new(10.21, 10), 2));
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Malformed_shoreline_headers_and_counts_have_a_data_failure()
    {
        foreach (var length in new[] { 0, 3, 36, 43 })
            Assert.Throws<InvalidDataException>(() => GlobalLandReference.ReadPolygon(new byte[length]));
        var polygon = new byte[44 + 4 + 4 * 16];
        BinaryPrimitives.WriteInt32LittleEndian(polygon, 5);
        BinaryPrimitives.WriteInt32LittleEndian(polygon.AsSpan(36), 1);
        BinaryPrimitives.WriteInt32LittleEndian(polygon.AsSpan(40), 4);
        BinaryPrimitives.WriteInt32LittleEndian(polygon.AsSpan(44), -1);
        Assert.Throws<InvalidDataException>(() => GlobalLandReference.ReadPolygon(polygon));
        BinaryPrimitives.WriteInt32LittleEndian(polygon.AsSpan(44), 0);
        Assert.Throws<InvalidDataException>(() => GlobalLandReference.ReadPolygon(polygon));
        BinaryPrimitives.WriteDoubleLittleEndian(polygon.AsSpan(48 + 16), double.NaN);
        Assert.Throws<InvalidDataException>(() => GlobalLandReference.ReadPolygon(polygon));
        // A correctly wound interior ring without a containing shell must fail as corrupt.
        var orphan = new byte[44 + 8 + 8 * 16];
        BinaryPrimitives.WriteInt32LittleEndian(orphan, 5);
        BinaryPrimitives.WriteInt32LittleEndian(orphan.AsSpan(36), 2);
        BinaryPrimitives.WriteInt32LittleEndian(orphan.AsSpan(40), 8);
        BinaryPrimitives.WriteInt32LittleEndian(orphan.AsSpan(48), 4);
        (double X, double Y)[] coordinates =
            [(0,0), (0,1), (1,0), (0,0), (2,2), (3,2), (2,3), (2,2)];
        for (var i = 0; i < coordinates.Length; i++)
        {
            BinaryPrimitives.WriteDoubleLittleEndian(orphan.AsSpan(52 + i * 16), coordinates[i].X);
            BinaryPrimitives.WriteDoubleLittleEndian(orphan.AsSpan(60 + i * 16), coordinates[i].Y);
        }
        var invalid = Assert.Throws<InvalidDataException>(() => GlobalLandReference.ReadPolygon(orphan));
        Assert.Contains("hole", invalid.Message, StringComparison.OrdinalIgnoreCase);

        var record = new byte[44];
        BinaryPrimitives.WriteInt32LittleEndian(record, 5);
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(36), int.MaxValue);
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(40), int.MaxValue);
        Assert.Throws<InvalidDataException>(() => GlobalLandReference.ReadPolygon(record));
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Clearance_mode_defaults_to_enabled_and_supports_explicit_rollback()
    {
        Assert.Equal(10, StrictGeography.PreferredOffshoreClearanceNauticalMiles);
        Assert.Equal(18.52, StrictGeography.PreferredOffshoreClearanceKilometers);
        Assert.Equal(OpenSeaClearanceConfiguration.ModeValue.Enabled, OpenSeaClearanceConfiguration.Resolve(null));
        Assert.Equal(OpenSeaClearanceConfiguration.ModeValue.Enabled, OpenSeaClearanceConfiguration.Resolve("invalid"));
        Assert.Equal(OpenSeaClearanceConfiguration.ModeValue.Off, OpenSeaClearanceConfiguration.Resolve("Off"));
        Assert.Equal(OpenSeaClearanceConfiguration.ModeValue.Shadow, OpenSeaClearanceConfiguration.Resolve("Shadow"));
        Assert.Equal(OpenSeaClearanceConfiguration.ModeValue.Enabled, OpenSeaClearanceConfiguration.Resolve("Enabled"));
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Source_backed_fairway_links_override_land_mask_only_when_exact_and_restriction_safe()
    {
        var first = new GeoPoint(57.10855, 23.94975);
        var second = new GeoPoint(57.0691333, 24.0083);
        var third = new GeoPoint(57.0607667, 24.0276333);
        (GeoPoint First, GeoPoint Second)[] guideLinks = [(first, second), (second, third)];
        var restrictionsPreserved = new HashSet<(GeoPoint, GeoPoint)>(guideLinks);
        bool PreservesRestrictions(GeoPoint start, GeoPoint end) =>
            restrictionsPreserved.Contains((start, end)) || restrictionsPreserved.Contains((end, start));

        Assert.True(RouteFinalizer.CanUseVerifiedFairwayLinks("https://authority.example/fairway", guideLinks, PreservesRestrictions));
        Assert.False(RouteFinalizer.CanUseVerifiedFairwayLinks(null, guideLinks, PreservesRestrictions));
        Assert.False(RouteFinalizer.CanUseVerifiedFairwayLinks("https://authority.example/fairway", guideLinks, (_, _) => false));
        Assert.True(RouteFinalizer.IsVerifiedFairwayLink(first, second, new HashSet<(GeoPoint, GeoPoint)>(guideLinks)));
        Assert.False(RouteFinalizer.IsVerifiedFairwayLink(first, third, new HashSet<(GeoPoint, GeoPoint)>(guideLinks)));
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Canaveral_guide_uses_the_NOAA_verified_fairway_links()
    {
        var fairway = PortApproachCatalog.VerifiedFairway(new(28.410001634, -80.61679249));

        Assert.NotNull(fairway);
        Assert.Equal("https://www.charts.noaa.gov/ENCs/ENCs.shtml", fairway.Value.Source);
        Assert.Equal(8, fairway.Value.Guide.Count - 1);
        Assert.Contains(
            fairway.Value.Guide.Zip(fairway.Value.Guide.Skip(1)),
            link => link.First == new GeoPoint(28.410001634, -80.61679249) && link.Second == new GeoPoint(28.410013078, -80.611099832)
        );
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Default_index_path_finds_the_sidecar_inside_the_movable_library_folder()
    {
        var path = GlobalLandReference.FindDefaultPath(AppContext.BaseDirectory);

        Assert.True(File.Exists(path));
        Assert.Contains("Network/Data/External/land-polygons-split-4326/2026-12-22/land-index.sqlite", path, StringComparison.Ordinal);
        var reference = new GlobalLandReference(path);
        Assert.Equal(GlobalLandReference.SegmentStatus.LandIntersection, reference.Check(new(40.758, -74.0), new(40.758, -73.9), 0));
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(120, -60)]
    [InlineData(-60, 120)]
    [InlineData(160, -160)]
    public void Long_open_ocean_route_returns_only_global_clearance_checked_chords(double from, double to)
    {
        var indexPath = GlobalLandReference.FindDefaultPath(AppContext.BaseDirectory);
        var reference = new GlobalLandReference(indexPath);
        var route = MaritimeRouteService.CreateDefault().CalculateRoute(
            [RouteStop.Coordinate(-55, from), RouteStop.Coordinate(-55, to)]
        );
        var leg = Assert.Single(route.Legs);
        var expectedEndLongitude = Math.Abs(to - from) > 180 ? to + Math.Sign(from - to) * 360 : to;

        Assert.Equal(new GeoPoint(-55, from), leg.WaterPoints[0]);
        Assert.Equal(new GeoPoint(-55, expectedEndLongitude), leg.WaterPoints[^1]);
        Assert.True(leg.DistanceNauticalMiles > 0);
        Assert.All(
            leg.WaterPoints.Zip(leg.WaterPoints.Skip(1)),
            edge => Assert.Equal(
                GlobalLandReference.SegmentStatus.CoveredClear,
                reference.Check(edge.First, edge.Second, StrictGeography.PreferredOffshoreClearanceKilometers)
            )
        );
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Check_distinguishes_land_clear_water_and_unavailable_coverage()
    {
        using var index = TestIndex.Create([Rectangle(10, 10, 11, 11)]);
        var reference = new GlobalLandReference(index.Path);

        Assert.Equal(GlobalLandReference.SegmentStatus.LandIntersection, reference.Check(new(10.5, 9.9), new(10.5, 11.1), 1));
        Assert.True(reference.Inspect(new(10.5, 9.9), new(10.5, 11.1), 0).LandOverlapKilometers > 0);
        Assert.Equal(GlobalLandReference.SegmentStatus.ClearanceDeficient, reference.Check(new(9.995, 10.2), new(9.995, 10.8), 1));
        Assert.Equal(GlobalLandReference.SegmentStatus.CoveredClear, reference.Check(new(15, 15), new(15, 16), 1));
        Assert.Equal(GlobalLandReference.SegmentStatus.Unavailable, reference.Check(new(84, 10), new(84, 11), 1));
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Offshore_arc_can_span_multiple_close_vertices_but_stops_at_a_saved_waypoint()
    {
        using var index = TestIndex.Create([Rectangle(-154, -39.96, -150.1, -39.7)]);
        var reference = new GlobalLandReference(index.Path);
        var search = new GlobalLandDetourRefiner(reference, StrictGeography.Shared);
        var original = Enumerable.Range(0, 10).Select(i => new GeoPoint(-40, -154.3 + i * 0.5)).ToList();
        var noLinks = new HashSet<(GeoPoint, GeoPoint)>();
        var candidate = original.ToList();
        search.ExtendOffshoreCorridors(candidate, [], noLinks, null, CancellationToken.None);
        Assert.Equal(original[0], candidate[0]);
        Assert.Equal(original[^1], candidate[^1]);
        Assert.True(candidate.Count < original.Count);
        Assert.All(
            candidate.Zip(candidate.Skip(1)),
            edge => Assert.True(reference.IsClear(edge.First, edge.Second, StrictGeography.PreferredOffshoreClearanceKilometers, default))
        );

        var required = new HashSet<GeoPoint> { original[4] };
        search.ExtendOffshoreCorridors(original, [], noLinks, required, CancellationToken.None);
        Assert.Contains(required.Single(), original);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Check_finds_land_across_antimeridian_index_seam()
    {
        using var index = TestIndex.Create([Rectangle(-179.8, 0, -179.6, 0.2)]);
        var reference = new GlobalLandReference(index.Path);

        Assert.Equal(GlobalLandReference.SegmentStatus.LandIntersection, reference.Check(new(0.1, 179.5), new(0.1, -179.5), 1));
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Global_detour_refiner_uses_the_index_to_route_around_an_intersecting_island()
    {
        using var index = TestIndex.Create([Rectangle(-150.1, -40.1, -149.7, -39.9)]);
        var reference = new GlobalLandReference(index.Path);
        var start = new GeoPoint(-40, -150.5);
        var end = new GeoPoint(-40, -149.3);
        var route = new GlobalLandDetourRefiner(reference, StrictGeography.Shared)
            .Refine([start, end], [], new HashSet<(GeoPoint, GeoPoint)>(), CancellationToken.None);

        Assert.True(route.Count > 2);
        Assert.Equal(start, route[0]);
        Assert.Equal(end, route[^1]);
        Assert.All(
            route.Zip(route.Skip(1)),
            edge => Assert.Equal(GlobalLandReference.SegmentStatus.CoveredClear, reference.Check(edge.First, edge.Second, StrictGeography.PreferredOffshoreClearanceKilometers))
        );
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Global_detour_refiner_preserves_a_protected_approach_link()
    {
        using var index = TestIndex.Create([Rectangle(-150.1, -40.1, -149.7, -39.9)]);
        var start = new GeoPoint(-40, -150.5);
        var end = new GeoPoint(-40, -149.3);
        var original = new[] { start, end };
        var route = new GlobalLandDetourRefiner(new GlobalLandReference(index.Path), StrictGeography.Shared)
            .Refine(original, [], new HashSet<(GeoPoint, GeoPoint)> { (start, end) }, CancellationToken.None);

        Assert.Equal(original, route);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Global_detour_replaces_unprotected_vertices_inside_an_island()
    {
        using var index = TestIndex.Create([Rectangle(-150.1, -40.1, -149.7, -39.9)]);
        var reference = new GlobalLandReference(index.Path);
        var start = new GeoPoint(-40, -150.5);
        var inside = new GeoPoint(-40, -149.9);
        var end = new GeoPoint(-40, -149.3);
        var detour = new GlobalLandDetourRefiner(reference, StrictGeography.Shared);
        var route = detour.Refine([start, inside, end], [], new HashSet<(GeoPoint, GeoPoint)>(), CancellationToken.None);

        Assert.Equal(start, route[0]);
        Assert.Equal(end, route[^1]);
        Assert.DoesNotContain(inside, route);
        Assert.All(
            route.Zip(route.Skip(1)),
            edge => Assert.Equal(GlobalLandReference.SegmentStatus.CoveredClear, reference.Check(edge.First, edge.Second, 0))
        );
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Offshore_straightening_keeps_required_points()
    {
        using var index = TestIndex.Create([]);
        var start = new GeoPoint(-40, -150.5);
        var waypoint = new GeoPoint(-40.5, -149.9);
        var end = new GeoPoint(-40, -149.3);
        var reference = new GlobalLandReference(index.Path);
        var detour = new GlobalLandDetourRefiner(reference, StrictGeography.Shared);
        var original = new[] { start, waypoint, end };
        var noLinks = new HashSet<(GeoPoint, GeoPoint)>();

        Assert.Equal(new[] { start, end }, detour.Refine(original, [], noLinks, CancellationToken.None));
        Assert.Equal(original, detour.Refine(original, [], noLinks, CancellationToken.None, new HashSet<GeoPoint> { waypoint }));
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Check_returns_unavailable_for_corrupt_index()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"land-index-corrupt-{Guid.NewGuid():N}.sqlite");
        File.WriteAllText(path, "not a sqlite database");
        try
        {
            var reference = new GlobalLandReference(path);
            Assert.Equal(GlobalLandReference.SegmentStatus.Unavailable, reference.Check(new(10, 10), new(10, 11), 1));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Window_queries_recheck_every_chord_and_fail_closed_outside_coverage()
    {
        using var index = TestIndex.Create([Rectangle(9.99, 10.15, 10.01, 10.17)]);
        var search = new GlobalLandReference(index.Path).ForSearch();
        Assert.True(search.IsClear(new(10.05, 9.9), new(10.05, 10.1), 0, default));
        Assert.False(search.IsClear(new(10.16, 9.9), new(10.16, 10.1), 0, default));
        Assert.False(search.IsClear(new(83.6, 9.9), new(83.6, 10.1), StrictGeography.PreferredOffshoreClearanceKilometers, default));
        Assert.False(search.IsClear(new(10, 9.9), new(10, 10.1), double.NaN, default));
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void A_full_search_cache_reuses_the_next_coast_and_rechecks_evicted_land()
    {
        var islands = Enumerable.Range(0, 16384).Select(i =>
            Rectangle(1 + i % 128 * .001, 1 + i / 128 * .001, 1.0005 + i % 128 * .001, 1.0005 + i / 128 * .001));
        using var index = TestIndex.Create(islands.Append(Rectangle(10, 10, 10.1, 10.1)));
        var search = new GlobalLandReference(index.Path).ForSearch();
        Assert.True(search.IsClear(new(1.19, 1.01), new(1.19, 1.04), 0, default));
        Assert.Equal(16384, search.CachedPolygonCount);
        Assert.False(search.IsClear(new(10.05, 9.99), new(10.05, 10.12), 0, default));
        Assert.Equal(1, search.CachedPolygonCount);
        Assert.False(search.IsClear(new(1.0005, 1.0001), new(1.0005, 1.0009), 0, default));
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Search_propagates_caller_cancellation_and_keeps_missing_data_unavailable()
    {
        var reference = new GlobalLandReference(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.sqlite"));
        var a = new GeoPoint(-40, -150);
        var b = new GeoPoint(-40, -149);
        var search = reference.ForSearch();
        Assert.Equal(GlobalLandReference.SegmentStatus.Unavailable, reference.Check(a, b, 0));
        Assert.False(search.IsClear(a, b, 0, default));
        Assert.Throws<OperationCanceledException>(() => search.IsClear(a, b, 0, new CancellationToken(true)));
    }

    private static double[][] Rectangle(double minX, double minY, double maxX, double maxY) =>
        [[minX, minY], [minX, maxY], [maxX, maxY], [maxX, minY], [minX, minY]];

    // Creates a small on-disk R*Tree fixture that uses the production index schema.
    internal sealed class TestIndex : IDisposable
    {
        internal string Path { get; }

        private TestIndex(string path) => Path = path;

        internal static TestIndex Create(IEnumerable<double[][]> polygons)
        {
            SQLitePCL.Batteries_V2.Init();
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"land-index-{Guid.NewGuid():N}.sqlite");
            using var connection = new SqliteConnection($"Data Source={path}");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE metadata(key TEXT PRIMARY KEY, value TEXT NOT NULL); INSERT INTO metadata VALUES ('schema_version','1'); CREATE TABLE shapes(id INTEGER PRIMARY KEY, shape_record BLOB NOT NULL); CREATE VIRTUAL TABLE shape_bounds USING rtree(id,min_lon,max_lon,min_lat,max_lat);";
            command.ExecuteNonQuery();
            using var transaction = connection.BeginTransaction();
            var id = 0;
            foreach (var coordinates in polygons)
            {
                id++;
                var bytes = ShapeRecord(coordinates);
                using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = "INSERT INTO shapes VALUES ($id,$shape); INSERT INTO shape_bounds VALUES ($id,$minX,$maxX,$minY,$maxY);";
                insert.Parameters.AddWithValue("$id", id);
                insert.Parameters.AddWithValue("$shape", bytes);
                insert.Parameters.AddWithValue("$minX", coordinates.Min(point => point[0]));
                insert.Parameters.AddWithValue("$maxX", coordinates.Max(point => point[0]));
                insert.Parameters.AddWithValue("$minY", coordinates.Min(point => point[1]));
                insert.Parameters.AddWithValue("$maxY", coordinates.Max(point => point[1]));
                insert.ExecuteNonQuery();
            }
            transaction.Commit();
            return new(path);
        }

        private static byte[] ShapeRecord(double[][] points)
        {
            var bytes = new byte[44 + 4 + points.Length * 16];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, 5);
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(4), points.Min(point => point[0]));
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(12), points.Min(point => point[1]));
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(20), points.Max(point => point[0]));
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(28), points.Max(point => point[1]));
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(36), 1);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), points.Length);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(44), 0);
            for (var index = 0; index < points.Length; index++)
            {
                BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(48 + index * 16), points[index][0]);
                BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(56 + index * 16), points[index][1]);
            }
            return bytes;
        }

        public void Dispose() => File.Delete(Path);
    }
}
