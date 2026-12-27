using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Xunit;

namespace Passage.Routing.Tests;

// Exercise South Korean harbour connections with the same indexed checks as voyage previews.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class SouthKoreanPortTests
{
    private static readonly Lazy<MaritimeRouteService> Router = new(() => MaritimeRouteService.CreateIndexedDefault());

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(35.183333, 128.566667, 35.0764549, 128.8221727)]
    [InlineData(35.183333, 128.566667, 34.866093, 127.7216576)]
    [InlineData(35.183333, 128.566667, 34.783333, 126.383333)]
    [InlineData(36.9707034, 126.7842261, 37.0188645, 126.3909991)]
    [InlineData(35.0764549, 128.8221727, 34.866093, 127.7216576)]
    [InlineData(37.4459237, 126.6132243, 36.9707034, 126.7842261)]
    [InlineData(37.566667, 129.116667, 36.05, 129.383333)]
    [InlineData(35.4814855, 129.3892224, 35.0764549, 128.8221727)]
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
            Assert.InRange(GeographicDistance.Kilometers(pair[0], water[0]), 0, 1.1);
            Assert.InRange(GeographicDistance.Kilometers(pair[1], water[^1]), 0, 1.1);
            if (lat == 36.9707034)
            {
                Assert.DoesNotContain(water, point => point.Latitude > 37.15);
            }
            if (lat == 35.0764549)
            {
                Assert.DoesNotContain(water, point => point.Longitude > 128.9);
            }
            var shoreline = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared).ForSearch();
            foreach (var (from, to) in water.Zip(water.Skip(1)))
            {
                Assert.True(shoreline.IsClear(from, to, 0, deadline.Token), $"{from} to {to}");
            }
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(37.4459237, 126.6132243, 37.4328737, 126.5950866)]
    [InlineData(34.866093, 127.7216576, 34.866093, 127.7356576)]
    [InlineData(36.05, 129.383333, 36.0569105, 129.3955086)]
    [InlineData(35.183333, 128.566667, 35.1761298, 128.5796625)]
    [InlineData(34.783333, 126.383333, 34.7823753, 126.3628378)]
    [InlineData(37.566667, 129.116667, 37.5681188, 129.1296044)]
    [InlineData(36.9707034, 126.7842261, 36.9794421, 126.7951639)]
    [InlineData(35.0764549, 128.8221727, 35.0712764, 128.8091657)]
    [InlineData(37.0188645, 126.3909991, 37.0328578, 126.3905675)]
    [InlineData(35.4814855, 129.3892224, 35.4637236, 129.3863046)]
    public async Task Nearby_coordinate_uses_the_harbour_without_an_offshore_round_trip(
        double lat,
        double lon,
        double gpsLat,
        double gpsLon
    ) {
        var port = new GeoPoint(lat, lon);
        var gps = new GeoPoint(gpsLat, gpsLon) { IsCoordinateEndpoint = true };
        foreach (var reverse in new[] { false, true })
        {
            var stops = reverse ? new[] { gps, port } : [port, gps];
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var route = await Router.Value.GetRouteAsync(stops, deadline.Token);
            var water = WaterRouteGeometry.Points(route.Points);
            Assert.Equal(gps with { IsCoordinateEndpoint = false }, reverse ? water[0] : water[^1]);
            Assert.InRange(route.DistanceNauticalMiles!.Value, 0.01, 2.5);
            Assert.False(route.ValidationUncertain);
            foreach (var (from, to) in water.Zip(water.Skip(1)))
            {
                Assert.True(MaritimeGeography.Default.CanTravel(from, to, deadline.Token));
            }
        }
    }
}
