using Passage.Routing.Approaches;
using Passage.Routing.Contracts;
using Passage.Routing.Coastal;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Covers the real port pairs whose river and canal links were previously unavailable.
[Collection(nameof(WarmedRoutingCollection))]
public sealed class RiverAndCanalConnectionTests
{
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Montreal_Quebec_follows_the_mapped_st_lawrence_channel(bool reverse)
    {
        GeoPoint[] stops = [new(45.516667, -73.55), new(46.816667, -71.216667)];
        GeoPoint[] anchors = [new(45.515834769, -73.546043584), new(46.817, -71.198)];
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
