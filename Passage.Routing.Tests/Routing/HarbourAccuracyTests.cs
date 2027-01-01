using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Reproduces the historical Bradleys Head crossing and checks complete harbour approaches.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class HarbourAccuracyTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Klaipeda_Riga_keeps_clear_of_Cape_Kolka(bool inbound)
    {
        GeoPoint[] stops = [new(55.665, 21.145), new(56.9583, 24.0916)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(stops[0], water[0]);
        Assert.Equal(stops[^1], water[^1]);
        // The Irbe Strait is narrower than twice the preferred clearance.
        AssertDisplayedClearance(water, new(57.7590586, 22.6052839), minimumNauticalMiles: 5);
        // The exposed Lithuanian and Latvian coast is not part of the narrow-strait exception.
        AssertDisplayedClearance(water, new(56.2304082, 20.9804667));
        AssertDisplayedClearance(water, new(56.3723331, 20.9728682));
        AssertDisplayedClearance(water, new(57.3011944, 21.4272217));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task New_York_Auckland_stays_offshore_of_Acklins(bool inbound)
    {
        GeoPoint[] stops = [new(40.7, -74.016667), new(-36.83851, 174.77164)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        // Load the global index before the voyage's optional clearance timer starts.
        var router = MaritimeRouteService.CreateWarmedDefault();
        var route = await router.GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points)
            .Select(point => point with { Longitude = Antimeridian.Normalize(point.Longitude) }).ToArray();
        var coast = MaritimeNetworkLoader.LoadDefault().Coastline!;
        var local = water.Zip(water.Skip(1)).Where(
            edge => edge.First.Latitude is > 21 and < 25.5 && edge.Second.Latitude is > 21 and < 25.5 &&
                edge.First.Longitude is > -76 and < -72 && edge.Second.Longitude is > -76 and < -72
        ).ToArray();
        Assert.NotEmpty(local);
        Assert.All(
            local,
            edge =>
            {
                Assert.True(coast.HasReferenceClearance(edge.First, edge.Second, 18.52), $"Reference clearance below 10 NM from {edge.First} to {edge.Second}");
                Assert.True(StrictGeography.Shared.HasOffshoreClearance(edge.First, edge.Second, default), $"Offshore clearance failed from {edge.First} to {edge.Second}");
            }
        );
        Assert.DoesNotContain(water, point => point.Latitude is > 22.4 and < 22.75 && point.Longitude is > -74.3 and < -73.85);
        Assert.True(route.DistanceNauticalMiles < 8817, "The checked offshore bypass should also shorten the original voyage.");
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Auckland_Tauranga_keeps_open_sea_clearance_from_the_Coromandel_coast(bool inbound)
    {
        GeoPoint[] stops = [new(-36.83851, 174.77164), new(-37.66, 176.1776)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(stops[0], water[0]);
        Assert.Equal(stops[^1], water[^1]);
        // These points are the independent OSM shoreline nearest the reported route at Cape Colville,
        // the Mercury Bay headlands and the exposed Tairua coast, outside the port approaches.
        GeoPoint[] coast = [new(-36.4604253, 175.4029173), new(-36.64011, 175.77676), new(-36.71205, 175.81832), new(-37.05989, 175.89092)];
        foreach (var obstruction in coast)
        {
            AssertDisplayedClearance(water, obstruction);
        }
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tauranga_to_Hauraki_Gulf_coordinate_preserves_clearance_and_exact_water_stop(bool inbound)
    {
        GeoPoint[] stops = [new(-37.66, 176.1776), new(-36.7, 175.20000000000005) { IsCoordinateEndpoint = true }];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(stops[0] with { IsCoordinateEndpoint = false }, water[0]);
        Assert.Equal(stops[^1] with { IsCoordinateEndpoint = false }, water[^1]);
        Assert.InRange(route.DistanceNauticalMiles!.Value, 180, 220);
        // This exact coordinate is inside the Hauraki Gulf; the final inshore passage is west of Cape Colville.
        AssertDisplayedClearance(water, new(-36.4604253, 175.4029173), minimumNauticalMiles: 7);
        foreach (var obstruction in new GeoPoint[] { new(-36.64011, 175.77676), new(-36.71205, 175.81832), new(-37.05989, 175.89092) })
        {
            AssertDisplayedClearance(water, obstruction);
        }
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(StrictGeography.Shared.CanTravel(edge.First, edge.Second, default)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(45.3156235, 28.8608212, 46.250183, 30.6316237, false)]
    [InlineData(45.3156235, 28.8608212, 46.250183, 30.6316237, true)]
    [InlineData(45.4690451, 29.6996553, 45.7213867, 29.9714702, false)]
    [InlineData(45.4690451, 29.6996553, 45.7213867, 29.9714702, true)]
    public async Task Established_Danube_to_Odesa_offshore_clearance_is_preserved(
        double latitude,
        double longitude,
        double coastLatitude,
        double coastLongitude,
        bool inbound
    ) {
        GeoPoint[] stops = [new(latitude, longitude), new(46.494, 30.749)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        AssertDisplayedClearance(water, new(coastLatitude, coastLongitude));
    }

    private static void AssertDisplayedClearance(IReadOnlyList<GeoPoint> water, GeoPoint obstruction, double minimumNauticalMiles = 10)
    {
        const double kilometersPerDegree = 111.195;
        var longitudeScale = kilometersPerDegree * Math.Cos(obstruction.Latitude * Math.PI / 180);
        Coordinate Map(GeoPoint point) => new((point.Longitude - obstruction.Longitude) * longitudeScale, (point.Latitude - obstruction.Latitude) * kilometersPerDegree);
        var clearance = water.Zip(water.Skip(1)).Min(edge => new LineSegment(Map(edge.First), Map(edge.Second)).Distance(new Coordinate(0, 0)));
        Assert.True(clearance >= minimumNauticalMiles * 1.852, $"Shoreline {obstruction} clears only {clearance / 1.852:F2} NM.");
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sydney_route_clears_independent_Bradleys_Head_land_in_both_directions(bool inbound)
    {
        var fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "bradleys-head-independent-land.wkb");
        var land = new WKBReader().Read(File.ReadAllBytes(fixture));
        var factory = land.Factory;
        static Coordinate Position(GeoPoint point) => new(point.Longitude, point.Latitude);
        var historic = factory.CreateLineString([new(151.2376475962004, -33.8525), new(151.28589631414056, -33.83)]);
        Assert.True(land.Intersection(historic).Length > 0.002);

        GeoPoint[] stops = [new(-33.854167, 151.2), new(-34, 151.5)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        foreach (var (a, b) in route.Points.Zip(route.Points.Skip(1)))
        {
            Assert.False(a.IsPortReference || b.IsPortReference);
            Assert.Equal(0, land.Intersection(factory.CreateLineString([Position(a), Position(b)])).Length, 8);
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Southampton_links_the_upper_harbour_to_the_Solent_in_both_directions(bool inbound)
    {
        var port = new GeoPoint(50.9, -1.4);
        GeoPoint[] stops = [port, new(50.8, -1)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        var harbour = inbound ? water[^1] : water[0];
        Assert.InRange(harbour.Latitude, 50.88, 50.90);
        Assert.InRange(harbour.Longitude, -1.43, -1.38);
        Assert.Contains(water, p => p.Latitude is > 50.82 and < 50.88 && p.Longitude is > -1.43 and < -1.30);
        Assert.True((inbound ? route.Points[^1] : route.Points[0]).IsPortReference);
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
        Assert.Equal(GeographicDistance.NauticalMiles(water), route.DistanceNauticalMiles!.Value, 6);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Auckland_keeps_the_Rangitoto_guide_and_avoids_the_western_headland(bool inbound)
    {
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;
        var guide = new GeoPoint(-36.779, 174.82);
        var historic = new GeoPoint(-36.70725, 174.95072461694085);
        Assert.False(coastline.CanTravel(guide, historic));
        GeoPoint[] stops = [new(-36.83851, 174.77164), new(-37.633333, 176.166667)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        Assert.Contains(guide, route.Points);
        Assert.All(route.Points.Zip(route.Points.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Coastal_shortcut_removes_a_checked_backtrack_and_preserves_a_land_detour()
    {
        var factory = new GeometryFactory();
        var island = factory.ToGeometry(new Envelope(0.019, 0.021, -0.003, 0.003));
        GeoPoint[] points = [new(0, 0), new(0.03, 0.02), new(0, 0.04)];
        var open = new Coastline([]);
        var obstructed = new Coastline([island]);
        Assert.Equal(new[] { points[0], points[^1] }, CoastalApproachShortener.Shorten(points, open, default));
        Assert.Equal(points, CoastalApproachShortener.Shorten(points, obstructed, default));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Coastal_shortcut_removes_a_large_offshore_reversal_without_crossing_land()
    {
        var factory = new GeometryFactory();
        var island = factory.ToGeometry(new Envelope(0.19, 0.21, -0.03, 0.03));
        GeoPoint[] points = [new(0, 0), new(0.8, 0.2), new(0, 0.4)];
        Assert.Equal(new[] { points[0], points[^1] }, CoastalApproachShortener.Shorten(points, new Coastline([]), default));
        var obstructed = new Coastline([island]);
        var detour = CoastalApproachShortener.Shorten(points, obstructed, default);
        Assert.True(detour.Count > 2);
        Assert.Equal(points[0], detour[0]);
        Assert.Equal(points[^1], detour[^1]);
        Assert.All(detour.Zip(detour.Skip(1)), edge => Assert.True(obstructed.CanTravel(edge.First, edge.Second)));
        Assert.True(GeographicDistance.NauticalMiles(detour) < GeographicDistance.NauticalMiles(points));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Large_offshore_shortcuts_require_detailed_coverage_and_clear_reference_water()
    {
        var factory = new GeometryFactory();
        GeoPoint[] points = [new(0, 0), new(0.8, 0.2), new(0, 0.4)];
        var island = factory.ToGeometry(new Envelope(0.19, 0.21, -0.03, 0.03));
        var noCoverage = new Coastline([], shortcutValidationRegions: []);
        var referenceObstruction = new Coastline([], shortcutValidationRegions: [(new Envelope(-1, 1, -1, 1), island)]);
        var verifiedWater = new Coastline([], shortcutValidationRegions: [(new Envelope(-1, 1, -1, 1), factory.CreatePolygon())]);
        Assert.Equal(points, CoastalApproachShortener.Shorten(points, noCoverage, default));
        Assert.Equal(points, CoastalApproachShortener.Shorten(points, referenceObstruction, default));
        Assert.Equal(new[] { points[0], points[^1] }, CoastalApproachShortener.Shorten(points, verifiedWater, default));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Odesa_Sevastopol_route_does_not_backtrack_at_either_offshore_attachment(bool inbound)
    {
        GeoPoint[] stops = [new(46.483333, 30.733333), new(44.616667, 33.533333)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.DoesNotContain(new GeoPoint(46.49, 30.770350613451996), water);
        Assert.DoesNotContain(new GeoPoint(44.1545, 34.029), water);
        Assert.InRange(route.DistanceNauticalMiles!.Value, 150, 180);
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Auckland_Sydney_clears_the_northern_New_Zealand_headlands(bool inbound)
    {
        GeoPoint[] stops = [new(-36.83851, 174.77164), new(-33.854167, 151.2)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        foreach (var headland in new[] { new GeoPoint(-34.42, 173.018), new GeoPoint(-34.43, 172.68) })
        {
            var clearance = water.Zip(water.Skip(1)).Min(edge => GeographicDistance.SegmentKilometers(headland, edge.First, edge.Second));
            Assert.True(clearance >= 10 * 1.852, $"Northern New Zealand headland clearance was {clearance / 1.852:F1} NM.");
        }
        Assert.Equal(stops[0], water[0]);
        Assert.Equal(stops[^1], water[^1]);
        Assert.InRange(route.DistanceNauticalMiles!.Value, 1200, 1500);
        var independentHeads = new WKBReader().Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sydney-heads-independent-land.wkb")));
        var routeLine = independentHeads.Factory.CreateLineString(water.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray());
        Assert.Equal(0, independentHeads.Intersection(routeLine).Length, 8);
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(46.494, 30.749, false)]
    [InlineData(46.494, 30.749, true)]
    [InlineData(46.1045709, 32.9113286, false)]
    [InlineData(46.1045709, 32.9113286, true)]
    public async Task Kerch_voyages_also_clear_the_intermediate_southern_headland(double latitude, double longitude, bool inbound)
    {
        GeoPoint[] stops = [new(latitude, longitude), new(45.35503365937819, 36.48297672178973)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        var cape = new GeoPoint(44.39, 33.75);
        var clearance = water.Zip(water.Skip(1)).Min(edge => GeographicDistance.SegmentKilometers(cape, edge.First, edge.Second));
        Assert.True(clearance >= 10 * 1.852, $"The intermediate cape clearance was {clearance / 1.852:F1} NM.");
        Assert.Equal(stops[0], water[0]);
        Assert.Equal(stops[^1], water[^1]);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sevastopol_Yalta_can_reach_open_water_between_nearby_harbours(bool inbound)
    {
        GeoPoint[] stops = [new(44.621, 33.527), new(44.491227, 34.1710678)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        var cape = new GeoPoint(44.39, 33.75);
        var clearance = water.Zip(water.Skip(1)).Min(edge => GeographicDistance.SegmentKilometers(cape, edge.First, edge.Second));
        Assert.True(clearance >= 10 * 1.852, $"The coastal cape clearance was {clearance / 1.852:F1} NM.");
        Assert.Equal(stops[0], water[0]);
        Assert.Equal(stops[^1], water[^1]);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sevastopol_Kerch_leaves_the_coast_before_rounding_Cape_Sarych(bool inbound)
    {
        GeoPoint[] stops = [new(44.621, 33.527), new(45.35503365937819, 36.48297672178973)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        var cape = new GeoPoint(44.39, 33.75);
        var clearance = water.Zip(water.Skip(1)).Min(edge => GeographicDistance.SegmentKilometers(cape, edge.First, edge.Second));
        // The open-sea passage south of the headland must move away from the coast.
        Assert.True(clearance >= 10 * 1.852, $"Cape Sarych passage clearance was {clearance / 1.852:F1} NM.");
        Assert.Equal(stops[0], water[0]);
        Assert.Equal(stops[^1], water[^1]);
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Odesa_Sevastopol_keeps_offshore_clearance_from_Cape_Tarkhankut(bool inbound)
    {
        GeoPoint[] stops = [new(46.494, 30.749), new(44.621, 33.527)];
        if (inbound)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        // The independent archived coastline contains this headland point, well away from either port.
        var cape = new GeoPoint(45.35, 32.5);
        var clearance = water.Zip(water.Skip(1)).Min(edge => GeographicDistance.SegmentKilometers(cape, edge.First, edge.Second));
        Assert.True(clearance >= 10 * 1.852, $"The open-sea leg passes only {clearance / 1.852:F1} NM from Cape Tarkhankut.");
        Assert.Equal(stops[0], water[0]);
        Assert.Equal(stops[^1], water[^1]);
        Assert.Contains(new GeoPoint(44.632, 33.47), water);
        Assert.Contains(new GeoPoint(46.48, 30.78), water);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Berdiansk_Mariupol_route_clears_the_independent_spit(bool reverse)
    {
        var land = new WKBReader().Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "berdiansk-spit-independent-land.wkb")));
        GeoPoint[] stops = [new(46.7493553040733, 36.78284323207342), new(47.057, 37.5135)];
        if (reverse)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        var line = land.Factory.CreateLineString(water.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray());
        Assert.Equal(0, land.Intersection(line).Length, 8);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Skadovsk_offshore_route_clears_the_independent_Tendra_spit(bool reverse)
    {
        var land = new WKBReader().Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tendra-spit-independent-land.wkb")));
        GeoPoint[] stops = [new(46.1045709, 32.9113286), new(46.528, 30.94925)];
        if (reverse)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        var line = land.Factory.CreateLineString(water.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray());
        Assert.Equal(0, land.Intersection(line).Length, 8);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(45.4690451, 29.6996553, false)]
    [InlineData(45.4690451, 29.6996553, true)]
    [InlineData(45.3156235, 28.8608212, false)]
    [InlineData(45.3156235, 28.8608212, true)]
    [InlineData(45.42097575307707, 28.28560422584119, false)]
    [InlineData(45.42097575307707, 28.28560422584119, true)]
    public async Task Danube_departures_toward_Odesa_avoid_the_southern_offshore_junction(double latitude, double longitude, bool reverse)
    {
        GeoPoint[] stops = [new(latitude, longitude), new(46.494, 30.749)];
        if (reverse)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.DoesNotContain(new GeoPoint(45.18, 29.982), water);
        Assert.Equal(stops[0], water[0]);
        Assert.Equal(stops[^1], water[^1]);
    }


    // The outer clearance preference can lengthen these voyages while removing the original large detours.
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(46.1045709, 32.9113286, 44.621, 33.527, 162, false)]
    [InlineData(46.1045709, 32.9113286, 44.621, 33.527, 162, true)]
    [InlineData(45.028, 35.394, 44.621, 33.527, 185, false)]
    [InlineData(45.028, 35.394, 44.621, 33.527, 185, true)]
    [InlineData(45.18740313256034, 33.380028253273544, 46.494, 30.749, 175, false)]
    [InlineData(45.18740313256034, 33.380028253273544, 46.494, 30.749, 175, true)]
    public async Task Black_Sea_routes_avoid_large_offshore_reversals(
        double latitude,
        double longitude,
        double arrivalLatitude,
        double arrivalLongitude,
        double maximumNauticalMiles,
        bool reverse
    ) {
        GeoPoint[] stops = [new(latitude, longitude), new(arrivalLatitude, arrivalLongitude)];
        if (reverse)
        {
            Array.Reverse(stops);
        }
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(stops[0], water[0]);
        Assert.Equal(stops[^1], water[^1]);
        Assert.InRange(route.DistanceNauticalMiles!.Value, 1, maximumNauticalMiles);
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(44.491227, 34.1710678, 46.494, 30.749)]
    [InlineData(46.619, 31.021, 44.621, 33.527)]
    public async Task Offshore_clearance_does_not_reintroduce_large_course_reversals(double latA, double lonA, double latB, double lonB)
    {
        GeoPoint[] stops = [new(latA, lonA), new(latB, lonB)];
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        for (var i = 1; i < water.Count - 1; i++)
        {
            var incoming = GeographicDistance.Kilometers(water[i - 1], water[i]);
            var outgoing = GeographicDistance.Kilometers(water[i], water[i + 1]);
            var chord = GeographicDistance.Kilometers(water[i - 1], water[i + 1]);
            Assert.False(chord * chord < incoming * incoming + outgoing * outgoing && incoming + outgoing - chord >= 3);
        }
    }

}
