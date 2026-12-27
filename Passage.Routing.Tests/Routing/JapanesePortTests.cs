using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Exceptions;
using Xunit;

namespace Passage.Routing.Tests;

// Exercise Japanese harbour connections with the same indexed checks as voyage previews.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class JapanesePortTests
{
    private static readonly Lazy<MaritimeRouteService> Router = new(() => MaritimeRouteService.CreateIndexedDefault());

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(35.6045916, 139.7900253, 34.35, 132.466667)]
    [InlineData(35.016667, 138.5, 34.35, 132.466667)]
    [InlineData(35.4212826, 139.6808612, 34.35, 132.466667)]
    [InlineData(35.5, 139.766667, 35.3684317, 139.8660375)]
    [InlineData(35.5, 139.766667, 35.4212826, 139.6808612)]
    [InlineData(34.966667, 136.633333, 35.0198546, 136.8393111)]
    [InlineData(34.966667, 136.633333, 34.6457885, 135.4253881)]
    [InlineData(26.216667, 127.683333, 31.3915272, 130.5607427)]
    [InlineData(35.9186798, 140.6778297, 38.316667, 141.033333)]
    [InlineData(34.458004, 133.4466352, 34.4952684, 133.7268304)]
    [InlineData(34.4952684, 133.7268304, 34.697366, 135.2482224)]
    [InlineData(35.5309914, 140.0529066, 35.6045916, 139.7900253)]
    [InlineData(33.260774, 131.698668, 34.35, 132.466667)]
    [InlineData(33.65, 130.39, 32.716667, 129.85)]
    [InlineData(42.633333, 141.633333, 38.316667, 141.033333)]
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
            if (lat == 35.6045916 && otherLat == 34.35)
            {
                Assert.Equal(pair[0], water[0]);
                Assert.Equal(pair[1], water[^1]);
                Assert.Contains(water, p => p.Longitude is > 132.35 and < 132.45 && p.Latitude is > 34.1 and < 34.3);
                Assert.Contains(water, p => p.Longitude is > 134.9 and < 135.2 && p.Latitude is > 34.3 and < 34.65);
                Assert.DoesNotContain(water, p => p.Latitude > 35.61);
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
    [InlineData(35.9186798, 140.6778297, 35.9236795, 140.6909065)]
    [InlineData(34.458004, 133.4466352, 34.4445907, 133.4506455)]
    [InlineData(33.260774, 131.698668, 33.2798769, 131.7045909)]
    [InlineData(35.5309914, 140.0529066, 35.5398282, 140.0420479)]
    [InlineData(38.316667, 141.033333, 38.324095, 141.0517839)]
    [InlineData(42.633333, 141.633333, 42.624, 141.6240596)]
    [InlineData(32.716667, 129.85, 32.7143645, 129.8372727)]
    [InlineData(34.966667, 136.633333, 34.958, 136.652)]
    [InlineData(35.5, 139.766667, 35.4860108, 139.7695829)]
    [InlineData(26.216667, 127.683333, 26.228177, 127.6698984)]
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

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Moji_exits_east_without_backtracking_into_Kanmon_Strait()
    {
        var moji = new GeoPoint(33.9688, 131.009);
        var destination = new GeoPoint(33.89075, 131.118);
        foreach (var stops in new[] { new[] { moji, destination }, new[] { destination, moji } })
        {
            var route = await Router.Value.GetRouteAsync(stops, default);
            Assert.DoesNotContain(route.Points, p => p.Longitude < 131);
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Osaka_and_Kobe_stay_inside_the_bay_without_backtracking_to_the_southern_junction()
    {
        var osaka = new GeoPoint(34.6457885, 135.4253881);
        var kobe = new GeoPoint(34.697366, 135.2482224);
        foreach (var stops in new[] { new[] { osaka, kobe }, new[] { kobe, osaka } })
        {
            var route = await Router.Value.GetRouteAsync(stops, default);
            Assert.InRange(route.DistanceNauticalMiles!.Value, 8, 12);
            Assert.All(route.Points, p => Assert.True(p.Latitude > 34.63));
        }
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task A_land_based_directory_alias_cannot_relocate_an_exact_GPS_stop()
    {
        var city = new GeoPoint(34.966667, 136.633333) { IsCoordinateEndpoint = true };
        var water = new GeoPoint(34.958, 136.652) { IsCoordinateEndpoint = true };
        var error = await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(
            () => Router.Value.GetRouteAsync([city, water], default)
        );
        Assert.Equal(MaritimeRouteFailure.PointOnLand, error.Reason);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Hiroshima_cannot_connect_directly_across_the_islands_to_the_old_graph_vertex()
    {
        var shoreline = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared).ForSearch();
        Assert.False(shoreline.IsClear(new(34.35, 132.466667), new(34.2, 132.6), 0, default));
    }
}
