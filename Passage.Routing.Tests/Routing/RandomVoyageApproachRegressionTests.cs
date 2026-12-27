using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Reproduces the blocked port approaches from the seeded random voyage audit.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class RandomVoyageApproachRegressionTests
{
    private static readonly Lazy<MaritimeNetwork> Network = new(MaritimeNetworkLoader.LoadDefault);

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(53.533333, 8.583333)]
    [InlineData(49.65, -1.633333)]
    [InlineData(62.466667, 6.166667)]
    public async Task Amsterdam_reaches_the_inner_IJ_via_the_IJmuiden_sea_locks(
        double partnerLatitude,
        double partnerLongitude
    ) {
        var port = new GeoPoint(52.366667, 4.9);
        var partner = new GeoPoint(partnerLatitude, partnerLongitude);
        var water = await CheckBothDirections(port, partner);

        Assert.InRange(water[0].Latitude, 52.375, 52.393);
        Assert.InRange(water[0].Longitude, 4.885, 4.944);
        AssertPassesNear(water, new GeoPoint(52.465, 4.581), 1.2);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(28.7, -80.616667)]
    [InlineData(29.316667, -94.783333)]
    public async Task Jacksonville_reaches_the_port_through_the_St_Johns_River_entrance(
        double partnerLatitude,
        double partnerLongitude
    ) {
        var port = new GeoPoint(30.316667, -81.65);
        var partner = new GeoPoint(partnerLatitude, partnerLongitude);
        var water = await CheckBothDirections(port, partner);

        Assert.InRange(water[0].Latitude, 30.310, 30.416);
        Assert.InRange(water[0].Longitude, -81.668, -81.548);
        AssertPassesNear(water, new GeoPoint(30.3975, -81.3905), 1.2);
        AssertPassesNear(water, new GeoPoint(30.385, -81.560), 3);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(51.9, 4.483333, false)]
    [InlineData(55.6935, 12.8575, true)]
    public async Task Kiel_reaches_the_city_port_through_the_inner_fjord(
        double partnerLatitude,
        double partnerLongitude,
        bool isCoordinate
    ) {
        var port = new GeoPoint(54.316667, 10.133333);
        var partner = new GeoPoint(partnerLatitude, partnerLongitude) { IsCoordinateEndpoint = isCoordinate };
        var water = await CheckBothDirections(port, partner);

        Assert.InRange(water[0].Latitude, 54.318, 54.341);
        Assert.InRange(water[0].Longitude, 10.132, 10.158);
        AssertPassesNear(water, new GeoPoint(54.350, 10.162), 1.5);
        if (!isCoordinate)
        {
            AssertPassesNear(water, new GeoPoint(54.3425882, 9.9681995), 0.05);
        }
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task Amsterdam_GPS_route_reports_unavailable_when_the_strict_model_cannot_reach_the_terminal()
    {
        var port = new GeoPoint(52.366667, 4.9);
        var offshore = new GeoPoint(52.160125, 3.999875) { IsCoordinateEndpoint = true };
        var router = new MaritimeRouteService(Network.Value);
        foreach (var reverse in new[] { false, true })
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var failure = await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(
                () => router.GetRouteAsync(reverse ? [offshore, port] : [port, offshore], deadline.Token)
            );
            Assert.Equal(MaritimeRouteFailure.ValidationUncertain, failure.Reason);
        }
    }

    private static async Task<IReadOnlyList<GeoPoint>> CheckBothDirections(GeoPoint port, GeoPoint partner)
    {
        // Match API startup. The per-route deadline starts after the shoreline checksum and network load.
        var router = MaritimeRouteService.CreateWarmedDefault();
        var network = Network.Value;
        var coast = network.Coastline!;
        IReadOnlyList<GeoPoint> departureWater = [];
        foreach (var reverse in new[] { false, true })
        {
            var start = reverse ? partner : port;
            var end = reverse ? port : partner;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var route = await router.GetRouteAsync([start, end], deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();

            Assert.Equal(start.Latitude, route.Points[0].Latitude);
            Assert.Equal(start.Longitude, route.Points[0].Longitude, 8);
            Assert.Equal(end.Latitude, route.Points[^1].Latitude);
            Assert.Equal(end.Longitude, route.Points[^1].Longitude, 8);
            Assert.DoesNotContain(route.Points.Skip(1).SkipLast(1), point => point.IsPortReference);
            if (partner.IsCoordinateEndpoint)
            {
                Assert.False((reverse ? route.Points[0] : route.Points[^1]).IsPortReference);
            }

            var water = WaterRouteGeometry.Points(route.Points);
            Assert.True(water.Count >= 2);
            Assert.True(route.DistanceNauticalMiles > 0);
            Assert.Equal(GeographicDistance.NauticalMiles(water), route.DistanceNauticalMiles!.Value, 6);
            foreach (var (a, b) in water.Zip(water.Skip(1)))
            {
                var clear = partner.IsCoordinateEndpoint ? StrictGeography.Shared.CanTravel(a, b) : coast.CanTravel(a, b);
                Assert.True(clear, $"Invalid water segment {a} to {b}");
            }

            if (!reverse)
            {
                departureWater = water;
            }
            else
            {
                // Independent recalculation must reach the same water endpoint at the port.
                Assert.InRange(GeographicDistance.Kilometers(departureWater[0], water[^1]), 0, 0.1);
            }
        }

        return departureWater;
    }

    private static void AssertPassesNear(IReadOnlyList<GeoPoint> water, GeoPoint gate, double maximumKilometers)
    {
        Assert.Contains(
            water.Zip(water.Skip(1)),
            segment => GeographicDistance.SegmentKilometers(gate, segment.First, segment.Second) <= maximumKilometers
        );
    }
}
