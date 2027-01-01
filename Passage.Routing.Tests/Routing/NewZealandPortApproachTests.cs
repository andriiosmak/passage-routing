using System.Text.Json;
using NetTopologySuite.Geometries;
using Passage.Routing.Contracts;
using Passage.Routing.Coastal;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Reproduces shoreline crossings and wrong harbour landfalls from the New Zealand audit.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class NewZealandPortApproachTests
{
    // Each control lies on land in the independent LINZ or OpenStreetMap reference.
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("NZAKA", -43.853686, 172.938851)]
    [InlineData("NZAKL", -36.708913, 174.945212)]
    [InlineData("NZBLU", -46.594066, 168.336104)]
    [InlineData("NZGIS", -38.676154, 178.024733)]
    [InlineData("NZGMN", -42.429658, 171.204510)]
    [InlineData("NZNPE", -39.474543, 176.916775)]
    [InlineData("NZNSN", -41.261720, 173.270302)]
    [InlineData("NZNSN", -41.207551, 173.318346)]
    [InlineData("NZNSN", -40.756746, 173.829801)]
    [InlineData("NZNPL", -39.057198, 174.037904)]
    [InlineData("NZNPL", -39.053821, 174.034432)]
    [InlineData("NZOPX", -35.31506, 174.119539)]
    [InlineData("NZOPX", -35.185117, 174.304894)]
    [InlineData("NZPCN", -41.280237, 174.014305)]
    [InlineData("NZPCN", -41.231967, 174.145872)]
    [InlineData("NZLYT", -43.609287, 172.722798)]
    [InlineData("NZLYT", -43.602653, 172.860184)]
    [InlineData("NZLYT", -43.651294, 173.046961)]
    [InlineData("NZTKH", -40.828148, 172.895567)]
    [InlineData("NZTRG", -36.470565, 175.413346)]
    [InlineData("NZTIU", -44.393176, 171.261551)]
    [InlineData("NZWAG", -39.950564, 174.995214)]
    [InlineData("NZWLG", -41.284542, 174.826126)]
    [InlineData("NZWRE", -35.820294, 174.473294)]
    [InlineData("NZWSZ", -41.734623, 171.592866)]
    public async Task Public_route_clears_known_shoreline_obstructions_in_both_directions(
        string unlocode,
        double obstructionLatitude,
        double obstructionLongitude
    ) {
        const double kilometersPerDegree = Math.PI * GeographicDistance.EarthRadiusKilometers / 180;
        var longitudeScale = Math.Cos(obstructionLatitude * Math.PI / 180);
        var obstruction = new Coordinate(0, 0);
        Coordinate MapPoint(GeoPoint point) => new(
            (point.Longitude - obstructionLongitude) * kilometersPerDegree * longitudeScale,
            (point.Latitude - obstructionLatitude) * kilometersPerDegree
        );
        var (port, offshore) = ReadFixture(unlocode);
        foreach (var inbound in new[] { false, true })
        {
            var water = await RouteAsync(port, offshore, inbound);
            // Test the straight segment shown on the map, which can differ from a great-circle arc.
            var mapped = water.Select(MapPoint).ToArray();
            var clearance = mapped.Zip(mapped.Skip(1))
                .Min(edge => new LineSegment(edge.First, edge.Second).Distance(obstruction));
            Assert.True(clearance > 0.015, $"{unlocode} {(inbound ? "inbound" : "outbound")} passes {clearance:F3} km from the obstruction.");
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("NZBLU", -46.5924, 168.3355, 0.2)]
    [InlineData("NZGIS", -38.6747886, 178.0235632, 0.15)]
    [InlineData("NZGMN", -42.4442311, 171.200444, 0.15)]
    [InlineData("NZNPE", -39.47125, 176.911267, 0.15)]
    [InlineData("NZNSN", -41.2574667, 173.2739333, 0.2)]
    [InlineData("NZNPL", -39.056153, 174.0362601, 0.15)]
    [InlineData("NZOPX", -35.3118936, 174.1214117, 0.15)]
    [InlineData("NZPCN", -41.2816, 174.0083, 0.2)]
    [InlineData("NZLYT", -43.607953, 172.717143, 0.15)]
    [InlineData("NZTKH", -40.82335, 172.89645, 0.15)]
    [InlineData("NZTIU", -44.3907, 171.257, 0.15)]
    [InlineData("NZWAG", -39.9529, 175.024, 0.15)]
    [InlineData("NZWHR", -35.0443, 173.74415, 0.2)]
    [InlineData("NZWSZ", -41.7493, 171.5944, 0.15)]
    public async Task Public_route_reaches_the_intended_harbour_in_both_directions(
        string unlocode,
        double approachLatitude,
        double approachLongitude,
        double harbourRadiusKilometers
    ) {
        var approach = new GeoPoint(approachLatitude, approachLongitude);
        var (port, offshore) = ReadFixture(unlocode);
        foreach (var inbound in new[] { false, true })
        {
            var water = await RouteAsync(port, offshore, inbound);
            var harbourEnd = inbound ? water[^1] : water[0];
            Assert.InRange(GeographicDistance.Kilometers(harbourEnd, approach), 0, harbourRadiusKilometers);
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("NZWHR", 40, 75)]
    [InlineData("NZOPX", 95, 170)]
    public async Task Northland_ports_use_their_nearby_open_water_connections_in_both_directions(
        string unlocode,
        double minimumKilometers,
        double maximumKilometers
    ) {
        var (port, offshore) = ReadFixture(unlocode);
        foreach (var inbound in new[] { false, true })
        {
            var water = await RouteAsync(port, offshore, inbound);
            var kilometers = water.Zip(water.Skip(1)).Sum(edge => GeographicDistance.Kilometers(edge.First, edge.Second));
            Assert.InRange(kilometers, minimumKilometers, maximumKilometers);
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("NZAKA")]
    [InlineData("NZBLU")]
    [InlineData("NZGIS")]
    [InlineData("NZGMN")]
    [InlineData("NZNPE")]
    [InlineData("NZNSN")]
    [InlineData("NZNPL")]
    [InlineData("NZOPX")]
    [InlineData("NZPCN")]
    [InlineData("NZLYT")]
    [InlineData("NZTIU")]
    [InlineData("NZWAG")]
    [InlineData("NZWLG")]
    [InlineData("NZWSZ")]
    public async Task Directory_marker_is_the_water_endpoint_in_both_directions(string code)
    {
        var (port, offshore) = ReadFixture(code);
        foreach (var inbound in new[] { false, true })
        {
            var water = await RouteAsync(port, offshore, inbound);
            Assert.Equal(port, inbound ? water[^1] : water[0]);
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("NZAKA", 52)]
    [InlineData("NZGIS", 100)]
    [InlineData("NZNSN", 78)]
    [InlineData("NZTIU", 125)]
    [InlineData("NZTKH", 100)]
    [InlineData("NZLYT", 70)]
    public async Task Offshore_attachment_avoids_the_previous_large_detour(string code, double maximumNauticalMiles)
    {
        var (port, offshore) = ReadFixture(code);
        foreach (var inbound in new[] { false, true })
        {
            var water = await RouteAsync(port, offshore, inbound);
            var distance = GeographicDistance.NauticalMiles(water);
            var clearance = DescribeGlobalClearance(water);
            if (code == "NZTKH") AssertNoLandCrossingsOrClearanceHooks(water, code);
            Assert.True(
                distance is > 0 && distance <= maximumNauticalMiles,
                $"{code} {inbound} route distance {distance:F3} NM; 10NM checks: {clearance}; water points: {string.Join(";", water.Select(point => $"{point.Latitude:F6},{point.Longitude:F6}"))}"
            );
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("NZAKA", "NZTIU", 150)]
    [InlineData("NZAKL", "NZWRE", 100)]
    [InlineData("NZGIS", "NZTRG", 265)]
    [InlineData("NZNSN", "NZPCN", 135)]
    [InlineData("NZOPX", "NZWHR", 80)]
    [InlineData("NZORR", "NZLYT", 225)]
    [InlineData("NZPCN", "NZWLG", 85)]
    [InlineData("NZLYT", "NZTIU", 195)]
    public async Task Coastal_voyages_use_the_nearby_network_without_large_excursions(
        string originCode,
        string destinationCode,
        double maximumNauticalMiles
    ) {
        var (port, _) = ReadFixture(originCode);
        var (destination, _) = ReadFixture(destinationCode);
        foreach (var inbound in new[] { false, true })
        {
            var water = await RouteAsync(port, destination, inbound);
            var distance = GeographicDistance.NauticalMiles(water);
            var clearance = DescribeGlobalClearance(water);
            if (originCode == "NZGIS" && destinationCode == "NZTRG")
                AssertNoLandCrossingsOrClearanceHooks(water, $"{originCode}-{destinationCode}");
            Assert.True(
                distance is > 0 && distance <= maximumNauticalMiles,
                $"{originCode}-{destinationCode} {inbound} route distance {distance:F3} NM; 10NM checks: {clearance}; water points: {string.Join(";", water.Select(point => $"{point.Latitude:F6},{point.Longitude:F6}"))}"
            );
            Assert.Equal(port, inbound ? water[^1] : water[0]);
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("NZAKL", "NZTRG", -36.7132, 175.8181)]
    [InlineData("NZGIS", "NZTRG", -36.4696, 175.3695)]
    [InlineData("NZBLU", "NZORR", -45.7747, 170.7274)]
    [InlineData("NZPCN", "NZWLG", -40.9948, 174.3139)]
    public async Task Coastal_voyages_clear_independently_mapped_obstructions(
        string originCode,
        string destinationCode,
        double obstructionLatitude,
        double obstructionLongitude
    ) {
        var (port, _) = ReadFixture(originCode);
        var (destination, _) = ReadFixture(destinationCode);
        const double kilometersPerDegree = Math.PI * GeographicDistance.EarthRadiusKilometers / 180;
        var longitudeScale = Math.Cos(obstructionLatitude * Math.PI / 180);
        Coordinate MapPoint(GeoPoint point) => new(
            (point.Longitude - obstructionLongitude) * kilometersPerDegree * longitudeScale,
            (point.Latitude - obstructionLatitude) * kilometersPerDegree
        );
        foreach (var inbound in new[] { false, true })
        {
            var water = await RouteAsync(port, destination, inbound);
            var mapped = water.Select(MapPoint).ToArray();
            var clearance = mapped.Zip(mapped.Skip(1))
                .Min(edge => new LineSegment(edge.First, edge.Second).Distance(new Coordinate(0, 0)));
            Assert.True(clearance > 0.015, $"{originCode}–{destinationCode} passes {clearance:F3} km from mapped land.");
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Napier_and_Wellington_keep_the_smooth_offshore_course_in_both_directions()
    {
        var (port, _) = ReadFixture("NZNPE");
        var (destination, _) = ReadFixture("NZWLG");
        foreach (var inbound in new[] { false, true })
        {
            var water = await RouteAsync(port, destination, inbound);
            for (var index = 1; index < water.Count - 1; index++)
            {
                var incoming = GeographicDistance.Kilometers(water[index - 1], water[index]);
                var outgoing = GeographicDistance.Kilometers(water[index], water[index + 1]);
                var direct = GeographicDistance.Kilometers(water[index - 1], water[index + 1]);
                if (direct * direct < incoming * incoming + outgoing * outgoing)
                {
                    Assert.InRange(incoming + outgoing - direct, 0, 28);
                }
            }
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Greymouth_and_Westport_can_reach_the_offshore_clearance_zone_in_both_directions()
    {
        var (port, _) = ReadFixture("NZGMN");
        var (destination, _) = ReadFixture("NZWSZ");
        foreach (var inbound in new[] { false, true })
        {
            var water = await RouteAsync(port, destination, inbound);
            Assert.Contains(water.Zip(water.Skip(1)), edge => StrictGeography.Shared.HasOffshoreClearance(edge.First, edge.Second, default));
        }
    }

    private static (GeoPoint Port, GeoPoint Offshore) ReadFixture(string unlocode)
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "new-zealand-ports.json");
        using var fixture = JsonDocument.Parse(File.ReadAllText(fixturePath));
        var record = fixture.RootElement.GetProperty("ports").EnumerateArray()
            .Single(port => port.GetProperty("unlocode").GetString() == unlocode);
        var offshore = ReadPoint(record.GetProperty("offshore"));
        return (ReadPoint(record), offshore with { Longitude = ((offshore.Longitude + 540) % 360) - 180 });
    }

    private static GeoPoint ReadPoint(JsonElement point) =>
        new(point.GetProperty("latitude").GetDouble(), point.GetProperty("longitude").GetDouble());

    private static string DescribeGlobalClearance(IReadOnlyList<GeoPoint> water) =>
        GlobalLandReference.Shared is { } reference
            ? string.Join(
                ",",
                water.Zip(water.Skip(1)).Select(edge => reference.Check(edge.First, edge.Second, 18.52).ToString())
            )
            : "index-unavailable";

    private static void AssertNoLandCrossingsOrClearanceHooks(IReadOnlyList<GeoPoint> water, string route)
    {
        var reference = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared);
        var edges = water.Zip(water.Skip(1)).ToArray();
        Assert.All(edges, edge => Assert.Equal(GlobalLandReference.SegmentStatus.CoveredClear, reference.Check(edge.First, edge.Second, 0)));

        var clearances = edges.Select(edge => reference.Check(edge.First, edge.Second, 18.52)).ToArray();
        var leadingTransitionCount = clearances.TakeWhile(status => status != GlobalLandReference.SegmentStatus.CoveredClear).Count();
        var trailingTransitionCount = clearances.Reverse().TakeWhile(status => status != GlobalLandReference.SegmentStatus.CoveredClear).Count();
        var exposedBody = clearances.Skip(leadingTransitionCount).Take(clearances.Length - leadingTransitionCount - trailingTransitionCount);
        Assert.NotEmpty(exposedBody);
        Assert.All(exposedBody, status => Assert.Equal(GlobalLandReference.SegmentStatus.CoveredClear, status));

        var line = new LineString(water.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray());
        Assert.True(line.IsSimple, $"{route} route self-intersects; points: {string.Join(";", water.Select(point => $"{point.Latitude:F6},{point.Longitude:F6}"))}");
    }

    private static async Task<IReadOnlyList<GeoPoint>> RouteAsync(GeoPoint port, GeoPoint offshore, bool inbound)
    {
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;
        GeoPoint[] stops = inbound ? [offshore, port] : [port, offshore];
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, deadline.Token);
        var water = WaterRouteGeometry.Points(result.Points);
        Assert.True(water.Count >= 2);
        Assert.InRange(GeographicDistance.Kilometers(inbound ? water[0] : water[^1], offshore), 0, 0.001);
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
        return water;
    }
}
