using GeoPoint = Passage.Routing.Contracts.GeoPoint;
using System.Text.Json;
using NetTopologySuite.Geometries;
using Passage.Routing.Coastal;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Reproduces offshore gaps and land crossings and checks that coastal repairs never substitute unchecked chords.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class CoastalRoutingTests
{
    private static readonly Lazy<MaritimeNetwork> Network = new(MaritimeNetworkLoader.LoadDefault);
    private static readonly Lazy<Coastline> Shore = new(() => Network.Value.Coastline!);

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(44.406667, 8.861389, 37.933333, 23.65)]
    [InlineData(-36.83851, 174.77164, -37.633333, 176.166667)]
    [InlineData(-36.83851, 174.77164, 46.5, 30.77)]
    public async Task Production_routes_meet_ports_and_do_not_cross_indexed_land(double latA, double lonA, double latB, double lonB)
    {
        GeoPoint departure = new(latA, lonA);
        GeoPoint arrival = new(latB, lonB);
        var route = await new MaritimeRouteService(Network.Value).GetRouteAsync([departure, arrival], default);
        Assert.Equal(departure, route.Points[0]);
        Assert.Equal(arrival.Latitude, route.Points[^1].Latitude);
        Assert.InRange(Math.Abs((route.Points[^1].Longitude - arrival.Longitude) % 360), 0, 1e-9);
        for (var index = 1; index < route.Points.Count; index++)
        {
            var a = route.Points[index - 1];
            var b = route.Points[index];
            if (!a.IsPortReference && !b.IsPortReference)
            {
                Assert.True(Shore.Value.CanTravel(a, b), $"Land crossing: {a} → {b}");
            }
        }
        Assert.Equal(GeographicDistance.NauticalMiles(route.Points), route.DistanceNauticalMiles!.Value, 6);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Every_audited_port_resolves_to_an_actual_water_anchor()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "busy-ports-100.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var ports = document.RootElement.GetProperty("ports").EnumerateArray().ToArray();
        Assert.Equal(100, ports.Length);
        foreach (var port in ports)
        {
            var anchor = Shore.Value.ResolvePort(new(port.GetProperty("latitude").GetDouble(), port.GetProperty("longitude").GetDouble()));
            Assert.True(Shore.Value.IsWater(anchor), $"Invalid water anchor for {port.GetProperty("unlocode").GetString()}: {anchor}");
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Sydney_approach_reaches_the_port_and_exits_through_the_harbour_heads()
    {
        GeoPoint start = new(-33.866667, 151.2);
        var route = await new MaritimeRouteService(Network.Value).GetRouteAsync([start, new(-36.83851, 174.77164)], default);
        Assert.Equal(start.Latitude, route.Points[0].Latitude);
        Assert.Equal(start.Longitude, route.Points[0].Longitude);
        Assert.Contains(route.Points, point => point.Latitude > -33.842 && point.Longitude is > 151.25 and < 151.31);
        for (var index = 1; index < route.Points.Count; index++)
        {
            var a = route.Points[index - 1];
            var b = route.Points[index];
            if (!a.IsPortReference && !b.IsPortReference)
            {
                Assert.True(Shore.Value.CanTravel(a, b));
            }
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Guangzhou_river_approach_uses_mapped_water_beyond_the_port_search_box()
    {
        GeoPoint port = new(23.116667, 113.233333);
        var route = await new MaritimeRouteService(Network.Value).GetRouteAsync([port, new(23.07675, 113.463)], default);
        Assert.Equal(port.Latitude, route.Points[0].Latitude);
        Assert.True(route.DistanceNauticalMiles > 0);
        for (var index = 1; index < route.Points.Count; index++)
        {
            var a = route.Points[index - 1];
            var b = route.Points[index];
            if (!a.IsPortReference && !b.IsPortReference)
            {
                Assert.True(Shore.Value.CanTravel(a, b));
            }
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Hamburg_and_New_York_approaches_work_in_both_directions(bool reverse)
    {
        GeoPoint hamburg = new(53.55, 9.933333);
        GeoPoint newYork = new(40.7, -74.016667);
        GeoPoint[] stops = reverse ? [newYork, hamburg] : [hamburg, newYork];
        var route = await new MaritimeRouteService(Network.Value).GetRouteAsync(stops, default);
        Assert.Equal(stops[0].Latitude, route.Points[0].Latitude);
        Assert.Equal(stops[0].Longitude, route.Points[0].Longitude);
        Assert.Equal(stops[^1].Latitude, route.Points[^1].Latitude);
        Assert.Equal(stops[^1].Longitude, route.Points[^1].Longitude);
        Assert.True(route.DistanceNauticalMiles > 0);
        for (var index = 1; index < route.Points.Count; index++)
        {
            var a = route.Points[index - 1];
            var b = route.Points[index];
            if (!a.IsPortReference && !b.IsPortReference)
            {
                Assert.True(Shore.Value.CanTravel(a, b), $"Land crossing: {a} → {b}");
            }
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(-33.857, 151.282)] // Vaucluse: the old solid route crosses this headland.
    [InlineData(-33.87, 151.28)] // Dover Heights.
    public void Sydney_headlands_are_land_not_false_open_water(double latitude, double longitude)
    {
        Assert.False(Shore.Value.IsWater(new(latitude, longitude)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Sydney_inner_harbour_is_water_and_port_anchor_stays_near_the_selected_port()
    {
        Assert.True(Shore.Value.IsWater(new(-33.8585, 151.231)));
        GeoPoint port = new(-33.866667, 151.2);
        var anchor = Shore.Value.ResolvePort(port);
        Assert.InRange(GeographicDistance.Kilometers(port, anchor), 0, 0.5);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Land_reference_is_flagged_but_the_water_endpoint_stays_exact()
    {
        var route = await new MaritimeRouteService(Network.Value).GetRouteAsync([new(50.9, -1.4), new(40.7, -74.03)], default);
        Assert.True(route.Points[0].IsPortReference);
        Assert.False(route.Points[^1].IsPortReference);
        Assert.Equal(new GeoPoint(40.7, -74.03), route.Points[^1]);
        Assert.Equal(50.9, route.Points[0].Latitude);
        for (var index = 1; index < route.Points.Count; index++)
        {
            var a = route.Points[index - 1];
            var b = route.Points[index];
            if (a.IsPortReference || b.IsPortReference)
            {
                // Southampton is a city-centre directory reference, not a berth coordinate.
                Assert.InRange(GeographicDistance.Kilometers(a, b), 0, 2);
            }
            else
            {
                Assert.True(Shore.Value.CanTravel(a, b));
            }
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Distinct_water_stops_with_the_same_network_gateway_use_a_checked_local_approach()
    {
        var coast = new Coastline([]);
        var network = MaritimeGraphBuilder.Build([new NetworkLine([new(0, 0), new(0, 1)], null)], coast);
        var route = await new MaritimeRouteService(network).GetRouteAsync([new(0.3, 0), new(0, 0)], default);
        Assert.Equal(new GeoPoint(0.3, 0), route.Points[0]);
        Assert.Equal(new GeoPoint(0, 0), route.Points[^1]);
        Assert.True(route.DistanceNauticalMiles > 0);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Approximate_port_reference_does_not_anchor_to_a_nearer_isolated_pond()
    {
        var factory = new GeometryFactory();
        var land = factory.CreatePolygon(
            factory.CreateLinearRing([new(-0.1, -0.1), new(0.1, -0.1), new(0.1, 0.1), new(-0.1, 0.1), new(-0.1, -0.1)]),
            [factory.CreateLinearRing([new(-0.01, -0.01), new(0.01, -0.01), new(0.01, 0.01), new(-0.01, 0.01), new(-0.01, -0.01)])]
        );
        var coast = new Coastline([land]);
        var anchor = coast.ResolvePort(new(0, 0.02));
        Assert.True(anchor.Longitude > 0.1);
        Assert.True(coast.IsWater(anchor));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Verified_harbour_structure_blocks_an_older_water_polygon()
    {
        var factory = new GeometryFactory();
        var water = factory.ToGeometry(new Envelope(-1, 1, -1, 1));
        var structure = factory.ToGeometry(new Envelope(-0.1, 0.1, -0.1, 0.1));
        var coast = new Coastline([], [water], [structure]);

        Assert.False(coast.IsWater(new(0, 0)));
        Assert.False(coast.CanTravel(new(0, -0.5), new(0, 0.5)));
        Assert.True(coast.CanTravel(new(0.2, -0.5), new(0.2, 0.5)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Local_detour_avoids_an_island_and_retains_exact_endpoints()
    {
        var coast = Island();
        var start = new GeoPoint(0, -0.1);
        var end = new GeoPoint(0, 0.1);
        Assert.False(coast.CanTravel(start, end));
        var route = new CoastalPathFinder(coast).Find(start, end, default);
        Assert.Equal(start, route[0]);
        Assert.Equal(end, route[^1]);
        Assert.True(route.Count > 2);
        for (var i = 1; i < route.Count; i++)
        {
            Assert.True(coast.CanTravel(route[i - 1], route[i]));
        }
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Inland_endpoints_are_not_connected_with_fake_straight_routes()
    {
        var finder = new CoastalPathFinder(Island());
        Assert.Throws<MaritimeRouteUnavailableException>(() => finder.Find(new(0, 0), new(0, 0.1), default));
        Assert.ThrowsAny<OperationCanceledException>(() => finder.Find(new(0, -0.1), new(0, 0.1), new CancellationToken(true)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Inland_directory_reference_is_dashed_and_excluded_from_maritime_distance()
    {
        var route = await new MaritimeRouteService(Network.Value).GetRouteAsync([new(-36.83851, 174.77164), new(46.483333, 30.733333)], default);
        Assert.True(route.Points[^1].IsPortReference);
        Assert.Equal(46.483333, route.Points[^1].Latitude);
        var solidDistance = Enumerable.Range(1, route.Points.Count - 1)
            .Where(index => !route.Points[index - 1].IsPortReference && !route.Points[index].IsPortReference)
            .Sum(index => GeographicDistance.Kilometers(route.Points[index - 1], route.Points[index]) / 1.852);
        Assert.Equal(solidDistance, route.DistanceNauticalMiles!.Value, 6);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Antimeridian_checks_do_not_cut_across_the_world()
    {
        var coast = Island();
        Assert.True(coast.CanTravel(new(0, 179.9), new(0, -179.9)));
        Assert.True(coast.CanTravel(new(0, 179.9), new(0, 180.1)));
        Assert.False(coast.CanTravel(new(0, -0.1), new(0, 0.1)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Multi_stop_routes_include_intermediate_selected_ports()
    {
        GeoPoint[] stops = [new(44.406667, 8.861389), new(43.55, 10.3), new(37.933333, 23.65)];
        var route = await new MaritimeRouteService(Network.Value).GetRouteAsync(stops, default);
        Assert.Contains(stops[1], route.Points);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(0.03)]
    [InlineData(0.15)]
    public void Shoreline_search_crosses_tile_seams_and_retries_beyond_the_local_window(double north)
    {
        var factory = new GeometryFactory();
        var west = factory.CreatePolygon([
            new(-1, -1), new(0, -1), new(0, north), new(-1, north), new(-1, -1)]);
        var east = factory.CreatePolygon([
            new(0, -1), new(1, -1), new(1, north), new(0, north), new(0, -1)]);
        var coast = new Coastline([west, east]);

        var anchor = coast.ResolvePort(new GeoPoint(0, 0), shorelineOnly: true);

        Assert.True(coast.IsWater(anchor));
        Assert.Equal(north + 0.0001, anchor.Latitude, 8);
        Assert.Equal(0, anchor.Longitude, 8);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Blocked_shoreline_extensions_report_land()
    {
        var land = new GeometryFactory().CreatePolygon([
            new(-0.02, -0.02), new(0.02, -0.02), new(0.02, 0.02), new(-0.02, 0.02), new(-0.02, -0.02)]);
        var structure = new GeometryFactory().CreatePolygon([
            new(0.02001, -0.01), new(0.03, -0.01), new(0.03, 0.01), new(0.02001, 0.01), new(0.02001, -0.01)]);
        var coast = new Coastline([land], structures: [structure]);
        var error = Assert.Throws<Passage.Routing.Exceptions.MaritimeRouteUnavailableException>(() =>
            coast.ResolvePort(new GeoPoint(0, 0.019), shorelineOnly: true));
        Assert.Equal(Passage.Routing.Exceptions.MaritimeRouteFailure.EndpointOnLand, error.Reason);
        Assert.True(coast.IsWater(new GeoPoint(0, 0.031)));
    }

    private static Coastline Island()
    {
        var factory = new GeometryFactory();
        return new Coastline([factory.CreatePolygon([new(-0.02, -0.02), new(0.02, -0.02), new(0.02, 0.02), new(-0.02, 0.02), new(-0.02, -0.02)])]);
    }
}
