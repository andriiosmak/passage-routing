using System.Text.Json;
using NetTopologySuite.Geometries;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Regressions for the mapped Scheldt fairway and the two offshore approaches.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class RemainingPortApproachTests
{
    private static readonly Lazy<MaritimeNetwork> Network = new(MaritimeNetworkLoader.LoadDefault);

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public void Antwerp_route_stays_inside_the_mapped_main_fairway(bool reverse, bool historical, bool coordinate)
    {
        var factory = new GeometryFactory();
        using var document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "antwerp-main-fairway.geojson"))
        );
        var polygons = document.RootElement.GetProperty("geometry").GetProperty("coordinates").EnumerateArray().Select(
            polygon =>
            {
                var rings = polygon.EnumerateArray().Select(
                    ring => factory.CreateLinearRing(
                        ring.EnumerateArray().Select(pair => new Coordinate(pair[0].GetDouble(), pair[1].GetDouble())).ToArray()
                    )
                ).ToArray();
                return factory.CreatePolygon(rings[0], rings.Skip(1).ToArray());
            }
        ).ToArray();
        var water = factory.CreateMultiPolygon(polygons);
        var oldChord = factory.CreateLineString([new(4.100875, 51.373125), new(4.037375, 51.3985)]);
        Assert.False(water.Covers(oldChord));
        var port = historical ? RouteStop.Port(51.216667, 4.4) : RouteStop.Port(51.3501, 4.265278);
        var partner = coordinate ? RouteStop.Coordinate(51.3985, 4.037375) : RouteStop.Port(51.3985, 4.037375);
        var route = new MaritimeRouteService(Network.Value).CalculateRoute(reverse ? [partner, port] : [port, partner]);
        var points = route.Legs.Single().WaterPoints;
        var line = factory.CreateLineString(points.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray());
        Assert.True(water.Covers(line), "The route must follow the mapped river and main fairway.");
        Assert.InRange(GeographicDistance.Kilometers(reverse ? points[^1] : points[0], new GeoPoint(51.3501, 4.265278)), 0, 0.05);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public void Lianyungang_does_not_backtrack_to_the_northern_graph_attachment(bool reverse, bool historical, bool coordinate)
    {
        var port = historical ? RouteStop.Port(34.74005158, 119.450899337) : RouteStop.Port(34.742410316, 119.454061125);
        var partner = coordinate ? RouteStop.Coordinate(34.2995, 120.77625) : RouteStop.Port(34.2995, 120.77625);
        var route = new MaritimeRouteService(Network.Value).CalculateRoute(reverse ? [partner, port] : [port, partner]);
        var points = route.Legs.Single().WaterPoints;
        var direct = GeographicDistance.Kilometers(points[0], points[^1]) / 1.852;
        Assert.InRange(route.DistanceNauticalMiles, direct * 0.99, direct * 1.15);
        Assert.All(points, point => Assert.True(point.Latitude < 34.9));
        Assert.InRange(GeographicDistance.Kilometers(reverse ? points[^1] : points[0], new GeoPoint(34.742410316, 119.454061125)), 0, 0.05);
        Assert.All(points.Zip(points.Skip(1)), edge => Assert.True(Network.Value.Coastline!.CanTravel(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public void Dammam_reaches_a_ten_mile_open_water_corridor(bool reverse, bool historical, bool coordinate)
    {
        var port = historical ? RouteStop.Port(26.5, 50.2) : RouteStop.Port(26.496345315, 50.194575276);
        var partner = coordinate ? RouteStop.Coordinate(26.46125, 50.713) : RouteStop.Port(26.46125, 50.713);
        var route = new MaritimeRouteService(Network.Value).CalculateRoute(reverse ? [partner, port] : [port, partner]);
        var points = route.Legs.Single().WaterPoints;
        var coastline = Network.Value.Coastline!;
        var run = 0.0;
        var longest = 0.0;
        foreach (var (a, b) in points.Zip(points.Skip(1)))
        {
            Assert.True(coastline.CanUseExtendedShortcut(a, b));
            run = coastline.HasReferenceClearance(a, b, 18.52) ? run + GeographicDistance.Kilometers(a, b) : 0;
            longest = Math.Max(longest, run);
        }
        Assert.True(longest >= 18.52, "The route must contain at least 10 nm of continuous open-water clearance.");
        var ordered = reverse ? points.Reverse().ToArray() : points.ToArray();
        Assert.True(coastline.HasReferenceClearance(ordered[^2], ordered[^1], 5 * 1.852));
        Assert.InRange(GeographicDistance.Kilometers(reverse ? points[^1] : points[0], new GeoPoint(26.496345315, 50.194575276)), 0, 0.05);
    }
}
