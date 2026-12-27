using System.Text.Json;
using NetTopologySuite.Geometries;
using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

// Checks previously missed land crossings using independently sourced coastline polygons.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Geography")]
public sealed class ReviewedCoastlineTests
{
    private static readonly Lazy<MaritimeRouteService> Router = new(MaritimeRouteService.CreateDefault);

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData("lianyungang", 34.74005158, 119.450899337, 34.2995, 120.77625, 34.7505, 119.42740074, 34.7605, 119.39079963)]
    [InlineData("seattle", 47.599946403, -122.339766557, 47.32325, -122.4575, 47.599946403, -122.339766557, 47.59725, -122.3405)]
    [InlineData("vancouver", 49.291342393, -123.113350745, 49.07425, -123.37825, 49.3025, -123.10451100193087, 49.3225, -123.1505)]
    public void Reviewed_route_avoids_mapped_land(
        string portName,
        double latitude,
        double longitude,
        double offshoreLatitude,
        double offshoreLongitude,
        double previousStartLatitude,
        double previousStartLongitude,
        double previousEndLatitude,
        double previousEndLongitude
    ) {
        var factory = new GeometryFactory();
        using var document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", $"{portName}-review-coastline.geojson"))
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
        var land = factory.CreateMultiPolygon(polygons);
        var previous = factory.CreateLineString(
            [new(previousStartLongitude, previousStartLatitude), new(previousEndLongitude, previousEndLatitude)]
        );
        Assert.True(land.Intersects(previous));
        var port = RouteStop.Port(latitude, longitude);
        var offshore = RouteStop.Port(offshoreLatitude, offshoreLongitude);
        foreach (var reverse in new[] { false, true })
        {
            var route = Router.Value.CalculateRoute(reverse ? [offshore, port] : [port, offshore]);
            var line = factory.CreateLineString(
                route.Legs.Single().WaterPoints.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray()
            );
            Assert.False(land.Intersects(line), $"The {portName} route crosses the mapped coastline.");
        }
    }
}
