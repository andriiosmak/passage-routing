using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Xunit;

namespace Passage.Routing.Tests;

// Exercise North American harbour connections with the same indexed checks as voyage previews.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class NorthAmericanPortTests
{
    private static readonly Lazy<MaritimeRouteService> Router = new(() => MaritimeRouteService.CreateIndexedDefault());

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(43.25, -79.85, 45.515834769, -73.546043584)]
    [InlineData(33.7247241, -118.2424815, 33.759232, -118.179942)]
    [InlineData(45.515834769, -73.546043584, 46.817, -71.198)]
    [InlineData(29.9124205, -90.0980557, 29.483333, -89.683333)]
    [InlineData(46.817, -71.198, 48.333333, -70.883333)]
    [InlineData(46.516667, -84.35, 43.75, -81.733333)]
    [InlineData(48.4, -89.233333, 46.516667, -84.35)]
    [InlineData(43.25, -79.85, 42.316667, -83.033333)]
    [InlineData(46.516667, -84.35, 48.4, -89.233333)]
    [InlineData(48.4, -89.233333, 46.766667, -92.1)]
    [InlineData(42.316667, -83.033333, 42.983333, -82.416667)]
    [InlineData(43.75, -81.733333, 42.983333, -82.416667)]
    [InlineData(45.515834769, -73.546043584, 46.05, -73.116667)]
    [InlineData(46.35, -72.55, 46.817, -71.198)]
    [InlineData(46.817, -71.198, 50.1650962, -66.4744332)]
    [InlineData(48.333333, -70.883333, 46.817, -71.198)]
    [InlineData(30.216667, -93.25, 27.8356213, -97.3750861)]
    [InlineData(30.45, -91.183333, 30.0535751, -90.5670645)]
    [InlineData(33.759232, -118.179942, 33.7247241, -118.2424815)]
    [InlineData(40.6781741, -74.1414646, 39.95, -75.133333)]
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
            Assert.InRange(GeographicDistance.Kilometers(pair[0], water[0]), 0, 3);
            Assert.InRange(GeographicDistance.Kilometers(pair[1], water[^1]), 0, 3);
            if (lat == 43.25 && otherLat == 42.316667)
            {
                Assert.Contains(water, point => point.Longitude is > -79.26 and < -79.19 && point.Latitude is > 43 and < 43.2);
            }
            if (lat == 43.25 && otherLat == 45.515834769)
            {
                Assert.InRange(route.DistanceNauticalMiles!.Value, 310, 380);
                Assert.Contains(water, point => point.Latitude > 45.4 && point.Longitude is > -73.8 and < -73.6);
            }
            if (lat == 39.95 || otherLat == 39.95)
            {
                Assert.Contains(water, point => point.Latitude > 39.94 && point.Longitude is > -75.14 and < -75.12);
            }
            var shoreline = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared).ForSearch();
            foreach (var (from, to) in water.Zip(water.Skip(1)))
            {
                Assert.True(shoreline.IsClear(from, to, 0, deadline.Token), $"{from} to {to}");
            }
        }
    }
}
