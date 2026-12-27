using Passage.Routing.Coastal;
using System.Text.Json;
using NetTopologySuite.Geometries;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Checks that Shanghai reaches the selected Waigaoqiao container terminal water.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class ShanghaiTerminalTests
{
    private static readonly Lazy<MaritimeNetwork> Network = new(MaritimeNetworkLoader.LoadDefault);

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Shanghai_Hong_Kong_checks_harbour_water_and_offshore_clearance(bool reverse)
    {
        var network = Network.Value;
        var shanghai = RouteStop.Port(31.3401, 121.6511);
        var hongKong = RouteStop.Port(22.266667, 114.2);
        var stops = reverse ? new[] { hongKong.Position, shanghai.Position } : [shanghai.Position, hongKong.Position];
        var route = await new MaritimeRouteService(network, requireGlobalIndex: true).GetRouteAsync(stops, CancellationToken.None);
        var water = route.Points.Where(p => !p.IsPortReference).ToArray();
        var legs = water.Zip(water.Skip(1)).ToArray();
        // Include both complete legs crossing the offshore gates south of Hong Kong
        // and east of the Yangtze entrance. Test the enclosed harbour legs for land below.
        var exposed = legs.Where(
            edge => Math.Min(edge.First.Latitude, edge.Second.Latitude) < 31.0 &&
                Math.Max(edge.First.Latitude, edge.Second.Latitude) > 21.8 &&
                Math.Max(edge.First.Longitude, edge.Second.Longitude) > 114.3
        ).ToArray();
        Assert.NotEmpty(exposed);
        var shoreline = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared).ForSearch();
        foreach (var (start, end) in legs)
        {
            Assert.True(shoreline.IsClear(start, end, 0, CancellationToken.None), $"Land crossing from {start} to {end}");
        }
        foreach (var (start, end) in exposed)
        {
            Assert.True(shoreline.IsClear(start, end, 18.52, CancellationToken.None), $"Under 10 NM from {start} to {end}");
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(false, false, 1)]
    [InlineData(false, false, 2)]
    [InlineData(false, true, 0)]
    [InlineData(false, true, 1)]
    [InlineData(false, true, 2)]
    [InlineData(true, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(true, false, 2)]
    [InlineData(true, true, 0)]
    [InlineData(true, true, 1)]
    [InlineData(true, true, 2)]
    public void Shanghai_reaches_Waigaoqiao_in_both_directions(bool reverse, bool historical, int partner)
    {
        var network = Network.Value;
        var service = new MaritimeRouteService(network);
        var shanghai = historical ? RouteStop.Port(31.216667, 121.5) : RouteStop.Port(31.3401, 121.6511);
        var offshore = partner switch
        {
            0 => RouteStop.Port(29.883333, 121.55),
            1 => RouteStop.Port(35.365278, 119.533333),
            _ => RouteStop.Port(1.283333, 103.85)
        };
        var route = service.CalculateRoute(reverse ? [offshore, shanghai] : [shanghai, offshore]);
        var water = route.Legs.Single().WaterPoints;
        var terminal = reverse ? water[^1] : water[0];
        Assert.InRange(GeographicDistance.Kilometers(terminal, new GeoPoint(31.3401, 121.6511)), 0, 0.05);
        var approach = reverse ? water.Reverse().Take(3).ToArray() : water.Take(3).ToArray();
        var direct = GeographicDistance.Kilometers(approach[0], approach[2]);
        var travelled = GeographicDistance.Kilometers(approach[0], approach[1]) +
            GeographicDistance.Kilometers(approach[1], approach[2]);
        Assert.InRange(travelled, direct, direct * 1.05);
        for (var i = 1; i < water.Count; i++)
        {
            Assert.True(network.Coastline!.CanTravel(water[i - 1], water[i]), $"Land crossing: {water[i - 1]} → {water[i]}");
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shanghai_estuary_avoids_the_mapped_Jiuduansha_tidal_flat(bool reverse)
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "jiuduansha-tidal-flat.json");
        using var fixture = JsonDocument.Parse(File.ReadAllText(fixturePath));
        var coordinates = fixture.RootElement.GetProperty("coordinates").EnumerateArray()
            .Select(pair => new Coordinate(pair[0].GetDouble(), pair[1].GetDouble())).ToArray();
        var factory = new GeometryFactory();
        var flat = factory.CreatePolygon(coordinates);
        var oldChord = factory.CreateLineString([new(121.8195, 31.2015), new(122.34225, 31.039)]);
        Assert.True(flat.Intersects(oldChord));

        var shanghai = RouteStop.Port(31.3401, 121.6511);
        var partner = RouteStop.Port(35.365278, 119.533333);
        var route = new MaritimeRouteService(Network.Value).CalculateRoute(
            reverse ? [partner, shanghai] : [shanghai, partner]
        );
        var routeCoordinates = route.Legs.Single().WaterPoints
            .Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray();
        var line = factory.CreateLineString(routeCoordinates);
        Assert.False(flat.Intersects(line), "The Shanghai approach crosses the mapped tidal flat.");
    }
}
