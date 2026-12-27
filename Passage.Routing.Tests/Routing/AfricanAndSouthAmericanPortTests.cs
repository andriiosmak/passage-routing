using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Xunit;

namespace Passage.Routing.Tests;

// Exercise African and South American harbour connections with the same indexed checks as voyage previews.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class AfricanAndSouthAmericanPortTests
{
    private static readonly Lazy<MaritimeRouteService> Router = new(() => MaritimeRouteService.CreateIndexedDefault());

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(35.8798364, -5.5173967, 33.125144, -8.6277024)]
    [InlineData(-28.794794, 32.04371, -29.8856457, 31.0300555)]
    [InlineData(31.1469684, 29.8335861, 31.1419136, 29.7967192)]
    [InlineData(-33.0160605, 17.9860149, -33.916667, 18.416667)]
    [InlineData(19.38525, 37.33045, 29.966667, 32.55)]
    [InlineData(35.8212384, -0.2604205, 36.75, 5.083333)]
    [InlineData(33.125144, -8.6277024, 33.6, -7.616667)]
    [InlineData(31.4642598, 31.7656638, 31.099, 29.624)]
    [InlineData(-4.0483633, 39.624373, -6.816667, 39.3)]
    [InlineData(5.25, -4.016667, 5.631944444, 0.015555556)]
    [InlineData(29.683333, 32.366667, 29.966667, 32.55)]
    [InlineData(-25.962777778, 32.544722222, -28.794794, 32.04371)]
    [InlineData(6.4, 3.4, 36.8, 10.3)]
    [InlineData(5.631944444, 0.015555556, 6.133333, 1.283333)]
    [InlineData(11.6, 43.133333, 19.38525, 37.33045)]
    [InlineData(-2.5650681, -44.3809859, -1.539931, -48.74869)]
    [InlineData(-23.9269356, -46.3282409, -25.4990437, -48.5315065)]
    [InlineData(-20.2947271, -40.246731, -21.8571994, -41.0147643)]
    [InlineData(-22.9441117, -43.8102334, -23.0624969, -44.2292055)]
    [InlineData(-21.8571994, -41.0147643, -12.966667, -38.516667)]
    [InlineData(-12.0444432, -77.148867, -33.593719, -71.6195843)]
    [InlineData(-32.6579096, -60.7336573, -33.0583406, -60.5696597)]
    [InlineData(-23.8105376, -45.3881524, -22.8923652, -43.1983614)]
    [InlineData(-32.103467, -52.1010376, -26.916667, -48.633333)]
    [InlineData(10.3153858, -75.510746, 3.883333, -77.066667)]
    [InlineData(-1.539931, -48.74869, -3.133333, -60.016667)]
    [InlineData(-33.593719, -71.6195843, -32.766667, -71.533333)]
    [InlineData(-22.91555492, -43.78307644, -22.9441117, -43.8102334)]
    [InlineData(-12.75, -38.616667, -12.966667, -38.516667)]
    [InlineData(-8.4, -34.966667, -12.966667, -38.516667)]
    [InlineData(-1.45, -48.5, -1.539931, -48.74869)]
    [InlineData(-33.883333, -58.416667, -33.0583406, -60.5696597)]
    public async Task Harbour_connections_reach_checked_water_in_both_directions(
        double lat,
        double lon,
        double otherLat,
        double otherLon
    ) {
        var router = Router.Value;
        var stops = new[] { new GeoPoint(lat, lon), new GeoPoint(otherLat, otherLon) };
        foreach (var pair in new[] { stops, stops.Reverse().ToArray() })
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var route = await router.GetRouteAsync(pair, deadline.Token);
            Assert.False(route.ValidationUncertain);
            Assert.Equal(pair[0], route.Points[0] with { IsPortReference = false });
            Assert.Equal(pair[1], route.Points[^1] with { IsPortReference = false });
            var water = WaterRouteGeometry.Points(route.Points);
            Assert.True(water.Count >= 2);
            Assert.True(route.DistanceNauticalMiles > 0);
            if (lon == -48.5 && otherLon == -48.74869)
            {
                Assert.DoesNotContain(water, point => point.Latitude > -0.75);
            }
            var shoreline = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared).ForSearch();
            foreach (var (from, to) in water.Zip(water.Skip(1)))
            {
                Assert.True(shoreline.IsClear(from, to, 0, deadline.Token), $"{from} to {to}");
            }
        }
    }
}
