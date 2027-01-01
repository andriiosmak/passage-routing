using Passage.Routing.Geography;
using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class WaterwayTransitTests
{
    // The gate is a point inside the required reach, never an input to routing.
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("Panama", 9.395, -79.925, 8.89, -79.52, 9.118659, -79.756635, 51)]
    [InlineData("Kiel", 53.88, 9.12, 54.38, 10.18, 54.314389, 9.712556, 60)]
    [InlineData("Suez", 31.34, 32.36, 29.90, 32.56, 30.512121, 32.336788, 103)]
    [InlineData("Dardanelles", 39.94, 26.12, 40.45, 26.82, 40.13575, 26.373647, 51)]
    [InlineData("Ghent", 51.088428, 3.7273394, 51.3360643, 3.8197758, 51.216952, 3.804151, 18)]
    [InlineData("DanubeBlackSea", 44.3512329, 28.0200047, 44.1001947, 28.6267126, 44.213715, 28.3853, 37)]
    [InlineData("Welland", 42.876304, -79.248769, 43.2450606, -79.2166605, 43.105767, -79.200974, 25)]
    [InlineData("Malacca", 5, 98, 1.35, 103.4, 1.498, 102.89275, 441)]
    [InlineData("Hormuz", 26, 55, 25, 57.5, 26.402, 56.27025, 240)]
    [InlineData("Singapore", 1.25, 103.55, 1.34, 104.4, 1.4315, 104.460871, 84)]
    [InlineData("Gibraltar", 35.95, -6.25, 36, -4.9, 35.96375, -5.456875, 72)]
    [InlineData("Dover", 50.75, 0.8, 51.35, 2, 51.0885, 1.502422, 69)]
    [InlineData("Bab", 13.5, 42.7, 12, 44, 12.5635, 43.4805, 144)]
    [InlineData("Bosphorus", 40.92, 28.98, 41.3, 29.16, 41.12125, 29.072672, 29)]
    [InlineData("Taiwan", 22, 119, 26, 121, 24.1, 119.107853, 303)]
    [InlineData("GreatBelt", 55.95, 10.85, 54.85, 10.85, 55.34875, 10.948064, 83)]
    [InlineData("Yangtze", 32.083333, 118.75, 32, 120.8, 32.229267, 119.677514, 144)]
    [InlineData("Manchester", 53.483333, -2.266667, 53.416667, -3, 53.377082, -2.565641, 41)]
    [InlineData("Houston", 29.75, -95.283333, 29.31, -94.69, 29.7318, -95.048, 55)]
    [InlineData("NorthSea", 52.366667, 4.9, 52.47, 4.52, 52.435909, 4.712951, 18)]
    [InlineData("Mississippi", 29.95, -90.05, 28.85, -89.43, 29.602352, -89.860411, 115)]
    [InlineData("Pearl", 23.116667, 113.233333, 22.3, 113.85, 23.0397, 113.350642, 81)]
    [InlineData("Elbe", 53.55, 9.933333, 53.91, 8.65, 53.800938, 9.354063, 60)]
    [InlineData("Rhine", 51.9, 4.483333, 51.98, 4.05, 51.89879, 4.28376, 22)]
    [InlineData("Danube", 45.416667, 28.083333, 45.333333, 28.85, 45.227117, 28.697348, 58)]
    [InlineData("Amazon", -3.133333, -60.016667, -2.416667, -54.716667, -2.54, -57.28, 424)]
    // The shared St. Lawrence guide leaves Sorel through the mapped channel at the head of Lake Saint-Pierre.
    [InlineData("Lawrence", 45.516667, -73.55, 46.816667, -71.216667, 46.07440635, -73.0236876, 147)]
    [InlineData("Thames", 51.46550716729209, 0.25559868597375646, 51.4294143, 0.7124169, 51.48575, 0.47125, 25)]
    [InlineData("Scheldt", 51.216667, 4.4, 51.45, 3.6, 51.4085, 4.005319, 33)]
    [InlineData("VolgaDon", 48.5471047, 44.5870318, 48.613322, 43.5065538, 48.492664, 44.202599, 63)]
    [InlineData("Parana", -32.9471448, -60.6179212, -33.3263934, -60.1761518, -33.180893, -60.377306, 39)]
    public void Port_routes_use_the_expected_reach_in_both_directions(
        string waterway, double startLat, double startLon, double endLat, double endLon,
        double gateLat, double gateLon, double maximumMiles)
    {
        var router = MaritimeRouteService.CreateIndexedDefault();
        var origin = RouteStop.Port(startLat, startLon);
        var destination = RouteStop.Port(endLat, endLon);
        foreach (var stops in new[] { new[] { origin, destination }, new[] { destination, origin } })
        {
            var leg = Assert.Single(router.CalculateRoute(stops).Legs);
            Assert.False(leg.ValidationUncertain, waterway);
            Assert.InRange(leg.DistanceNauticalMiles, 0.01, maximumMiles);
            Assert.DoesNotContain(leg.WaterPoints, point => point.IsPortReference);
            var gate = new GeoPoint(gateLat, gateLon);
            var segments = leg.WaterPoints.Zip(leg.WaterPoints.Skip(1));
            Assert.Contains(segments, pair => GeographicDistance.SegmentKilometers(gate, pair.First, pair.Second) <= 0.25);
        }
    }
}
