using System.Text.Json;
using NetTopologySuite.Geometries;
using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

// Checks the Jebel Ali transit route against the independently mapped Dubai shoreline.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Geography")]
public sealed class DubaiTransitCoastlineTests
{
    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Transit_clears_the_mapped_Dubai_shoreline(bool reverse, bool coordinate)
    {
        var factory = new GeometryFactory();
        using var document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "dubai-transit-coastline.json"))
        );
        var polygons = document.RootElement.GetProperty("geometry").GetProperty("coordinates")
            .EnumerateArray().Select(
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
        var land = factory.CreateMultiPolygon(polygons);
        var previous = factory.CreateLineString([new(55.20124648099436, 25.202), new(55.26754225818758, 25.262)]);
        Assert.True(land.Intersects(previous), "The original chord must cross the mapped coastline.");

        var port = coordinate ? RouteStop.Port(25.016667, 55.05) : RouteStop.Port(25.016122, 55.044422);
        var offshore = coordinate ? RouteStop.Coordinate(25.26525, 55.279) : RouteStop.Port(25.26525, 55.279);
        var route = MaritimeRouteService.CreateDefault().CalculateRoute(reverse ? [offshore, port] : [port, offshore]);
        var water = route.Legs.Single().WaterPoints;
        var line = factory.CreateLineString(water.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray());
        Assert.False(land.Intersects(line), "The route crosses the independently mapped Dubai coastline.");
        Assert.InRange(route.DistanceNauticalMiles, 0, 28);
    }
}
