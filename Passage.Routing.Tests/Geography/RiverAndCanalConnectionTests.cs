using Passage.Routing.Approaches;
using Passage.Routing.Contracts;
using Passage.Routing.Coastal;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Covers the real port pairs whose river and canal links were previously unavailable.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Geography")]
public sealed class RiverAndCanalConnectionTests
{
    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Eastern_arrivals_keep_the_eastern_harbour_fairway(bool reverse)
    {
        var shelter = RouteStop.Port(22.266667, 114.2);
        var yantian = RouteStop.Port(22.5848267, 114.2764533);
        var router = MaritimeRouteService.CreateIndexedDefault();
        var leg = Assert.Single(router.CalculateRoute(reverse ? [yantian, shelter] : [shelter, yantian]).Legs);

        Assert.False(leg.ValidationUncertain);
        Assert.InRange(leg.DistanceNauticalMiles, 30, 36);
        Assert.Contains(new GeoPoint(22.2925, 114.2205), leg.WaterPoints);
        AssertWater(leg.WaterPoints);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void London_directory_pin_matches_the_Dartford_water_endpoint_without_an_estuary_loop(bool reverse)
    {
        var london = RouteStop.Port(51.46550716729209, 0.25559868597375646);
        var grain = RouteStop.Port(51.4294143, 0.7124169);
        var router = MaritimeRouteService.CreateIndexedDefault();
        var leg = Assert.Single(router.CalculateRoute(reverse ? [grain, london] : [london, grain]).Legs);

        Assert.Equal(london.Position, reverse ? leg.WaterPoints[^1] : leg.WaterPoints[0]);
        Assert.DoesNotContain(leg.WaterPoints, point => point.IsPortReference);
        Assert.All(leg.WaterPoints, point => Assert.True(point.Longitude < 0.8));
        Assert.InRange(leg.DistanceNauticalMiles, 17, 26);
        Assert.False(leg.ValidationUncertain);
        AssertWater(leg.WaterPoints);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void London_and_Gateway_use_the_shared_Thames_approach_without_leaving_the_river(bool reverse)
    {
        var london = RouteStop.Port(51.46550716729209, 0.25559868597375646);
        var gateway = RouteStop.Port(51.504326459607206, 0.5059080374282731);
        var router = MaritimeRouteService.CreateIndexedDefault();
        var leg = Assert.Single(router.CalculateRoute(reverse ? [gateway, london] : [london, gateway]).Legs);

        Assert.Equal(london.Position, reverse ? leg.WaterPoints[^1] : leg.WaterPoints[0]);
        Assert.Equal(gateway.Position, reverse ? leg.WaterPoints[0] : leg.WaterPoints[^1]);
        Assert.All(leg.WaterPoints, point => Assert.InRange(point.Longitude, 0.25, 0.55));
        Assert.InRange(leg.DistanceNauticalMiles, 10, 15);
        Assert.False(leg.ValidationUncertain);
        AssertWater(leg.WaterPoints);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Causeway_Bay_exits_the_breakwaters_without_doubling_back_in_Victoria_Harbour(bool reverse)
    {
        var hongKong = RouteStop.Port(22.286364, 114.18831);
        var huizhou = RouteStop.Port(22.716667, 114.516667);
        var router = MaritimeRouteService.CreateIndexedDefault();
        var leg = Assert.Single(router.CalculateRoute(reverse ? [huizhou, hongKong] : [hongKong, huizhou]).Legs);
        var departure = reverse ? leg.WaterPoints.Reverse().ToArray() : leg.WaterPoints.ToArray();

        Assert.Equal(hongKong.Position, departure[0]);
        Assert.Contains(new GeoPoint(22.287952770032852, 114.1870836420855), departure);
        Assert.All(departure.TakeWhile(p => p.Latitude > 22.26), p => Assert.True(p.Longitude < 114.2));
        Assert.False(leg.ValidationUncertain);
        AssertWater(departure);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void North_Sea_Canal_stops_at_the_requested_outer_harbour_position(bool reverse)
    {
        var amsterdam = RouteStop.Port(52.366667, 4.9);
        var outerHarbour = RouteStop.Port(52.47, 4.52);
        var service = MaritimeRouteService.CreateIndexedDefault();
        var leg = Assert.Single(service.CalculateRoute(reverse ? [outerHarbour, amsterdam] : [amsterdam, outerHarbour]).Legs);

        var points = leg.WaterPoints;
        Assert.Equal(outerHarbour.Position, reverse ? points[0] : points[^1]);
        Assert.All(points, point => Assert.True(point.Longitude >= outerHarbour.Position.Longitude));
        Assert.Contains(points, point => point.Longitude is > 4.58 and < 4.64);
        Assert.False(leg.ValidationUncertain);
        AssertWater(points);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Thames_ports_join_at_Tilbury_without_going_out_to_the_estuary(bool reverse)
    {
        var london = RouteStop.Port(51.5, -0.0833329999999);
        var tilbury = RouteStop.Port(51.466667, 0.333333);
        var router = MaritimeRouteService.CreateIndexedDefault();
        var leg = Assert.Single(router.CalculateRoute(reverse ? [tilbury, london] : [london, tilbury]).Legs);

        var points = leg.WaterPoints;
        Assert.Equal(new GeoPoint(51.46550716729209, 0.25559868597375646), reverse ? points[^1] : points[0]);
        Assert.Equal(new GeoPoint(51.447805099254886, 0.3649), reverse ? points[0] : points[^1]);
        Assert.All(points, point => Assert.InRange(point.Longitude, 0.25, 0.365));
        Assert.InRange(leg.DistanceNauticalMiles, 4, 6);
        Assert.False(leg.ValidationUncertain);
        AssertWater(points);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Manaus_Santarem_uses_only_the_shared_inland_river_reach(bool reverse)
    {
        GeoPoint[] stops = [new(-3.133333, -60.016667), new(-2.416667, -54.716667)];
        GeoPoint[] anchors = [new(-3.145, -60.017), new(-2.4125, -54.739)];
        if (reverse)
        {
            Array.Reverse(stops);
            Array.Reverse(anchors);
        }

        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(anchors[0], water[0]);
        Assert.Equal(anchors[^1], water[^1]);
        Assert.InRange(route.DistanceNauticalMiles!.Value, 370, 430);
        Assert.All(water, point => Assert.True(point.Longitude < -54.6));
        AssertWater(water);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Montreal_Quebec_follows_the_mapped_st_lawrence_channel(bool reverse)
    {
        GeoPoint[] stops = [new(45.516667, -73.55), new(46.816667, -71.216667)];
        // Montreal’s cargo marker is a port reference. The water track starts at the Seaway junction.
        GeoPoint[] anchors = [new(45.51713381, -73.54529358), new(46.817, -71.198)];
        if (reverse)
        {
            Array.Reverse(stops);
            Array.Reverse(anchors);
        }

        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(anchors[0], water[0]);
        Assert.Equal(anchors[^1], water[^1]);
        Assert.InRange(route.DistanceNauticalMiles!.Value, 120, 155);
        Assert.Contains(water, point => point.Latitude > 46.4 && point.Longitude < -72);
        AssertWater(water);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Boston_New_York_follows_the_actual_cape_cod_canal(bool reverse)
    {
        GeoPoint[] stops = [new(42.35, -71.05), new(40.7, -74.016667)];
        if (reverse)
        {
            Array.Reverse(stops);
        }

        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.InRange(route.DistanceNauticalMiles!.Value, 200, 260);
        Assert.DoesNotContain(water, point => point.Latitude < 40.68);
        Assert.Contains(water, point => point.Latitude is > 41.76 and < 41.78 && point.Longitude is > -70.57 and < -70.53);
        AssertWater(water);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false, -37.07, 173.93)]
    [InlineData(true, -37.07, 173.93)]
    [InlineData(false, -39.0562, 174.0358)]
    [InlineData(true, -39.0562, 174.0358)]
    [InlineData(false, -36.83851, 174.77164)]
    [InlineData(true, -36.83851, 174.77164)]
    public async Task Manukau_reaches_Onehunga_through_the_western_harbour_entrance(bool reverse, double latitude, double longitude)
    {
        var anchor = new GeoPoint(-36.9345, 174.7833);
        GeoPoint[] stops = [anchor, new(latitude, longitude)];
        if (reverse)
        {
            Array.Reverse(stops);
        }

        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(anchor, reverse ? water[^1] : water[0]);
        Assert.Contains(water, point => point.Latitude is > -37.1 and < -37.07 && point.Longitude is > 174.38 and < 174.45);
        Assert.Contains(water, point => point.Longitude < 174.2);
        if (latitude < -37)
        {
            Assert.DoesNotContain(new GeoPoint(-37, 174), water);
        }
        AssertWater(water);
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Manukau_offshore_coordinate_preserves_the_smooth_strict_harbour_guide(bool reverse)
    {
        var port = RouteStop.Port(-36.9345, 174.7833);
        var offshore = RouteStop.Coordinate(-37.07, 173.93);
        var guide = PortApproachCatalog.HarbourApproach(port.Position)!;
        Assert.All(guide.Zip(guide.Skip(1)), edge => Assert.True(StrictGeography.Shared.CanTravel(edge.First, edge.Second)));
        var route = MaritimeRouteService.CreateDefault().CalculateRoute(reverse ? [offshore, port] : [port, offshore]);
        var water = reverse ? route.Legs[0].WaterPoints.Reverse().ToArray() : route.Legs[0].WaterPoints.ToArray();
        Assert.Equal(guide, water.Take(guide.Count).ToArray());
        Assert.Equal(offshore.Position, water[^1]);
        Assert.DoesNotContain(new GeoPoint(-37, 174), water);
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(StrictGeography.Shared.CanTravel(edge.First, edge.Second)));
    }

    private static void AssertWater(IReadOnlyList<GeoPoint> water)
    {
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
    }
}
