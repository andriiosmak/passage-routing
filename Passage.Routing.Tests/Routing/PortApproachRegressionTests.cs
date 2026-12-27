using GeoPoint = Passage.Routing.Contracts.GeoPoint;
using Passage.Routing.Coastal;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;
using Xunit.Abstractions;

namespace Passage.Routing.Tests;

// Guards public water geometry for the pilot routes and previously failing port approaches.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class PortApproachRegressionTests(ITestOutputHelper output)
{
    private static readonly Lazy<MaritimeNetwork> Network = new(MaritimeNetworkLoader.LoadDefault);

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(50.9, -1.4, 40.7, -74.016667, false)]
    [InlineData(50.9, -1.4, 40.7, -74.016667, true)]
    [InlineData(-36.83851, 174.77164, 49.2827, -123.1207, false)]
    [InlineData(-36.83851, 174.77164, 49.2827, -123.1207, true)]
    [InlineData(-36.83851, 174.77164, -33.866667, 151.2, false)]
    [InlineData(-36.83851, 174.77164, -33.866667, 151.2, true)]
    public async Task Pilot_routes_have_checked_public_water_geometry_and_reach_harbour_approaches(
        double departureLatitude,
        double departureLongitude,
        double arrivalLatitude,
        double arrivalLongitude,
        bool reverse
    ) {
        var network = Network.Value;
        var coastline = network.Coastline!;
        var departure = new GeoPoint(departureLatitude, departureLongitude);
        var arrival = new GeoPoint(arrivalLatitude, arrivalLongitude);
        GeoPoint[] stops = reverse ? [arrival, departure] : [departure, arrival];
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        var route = await new MaritimeRouteService(network).GetRouteAsync(stops, deadline.Token);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.True(water.Count >= 2);
        output.WriteLine($"Water endpoints: {water[0]} → {water[^1]}; public points: {water.Count}");
        Assert.DoesNotContain(water, point => point.IsPortReference);
        Assert.All(water, point => Assert.True(coastline.IsWater(point), $"Not water: {point}"));
        for (var index = 1; index < water.Count; index++)
        {
            Assert.True(coastline.CanTravel(water[index - 1], water[index]), $"Land crossing: {water[index - 1]} → {water[index]}");
        }
        Assert.True(route.DistanceNauticalMiles > 0);
        Assert.Equal(GeographicDistance.NauticalMiles(route.Points), route.DistanceNauticalMiles!.Value, 6);

        if (Math.Abs(departureLatitude - 50.9) < 0.01)
        {
            var southamptonWater = reverse ? water[^1] : water[0];
            var newYorkWater = reverse ? water[0] : water[^1];
            Assert.InRange(GeographicDistance.Kilometers(southamptonWater, departure), 0, 2);
            Assert.InRange(GeographicDistance.Kilometers(newYorkWater, arrival), 0, 1);
            Assert.Contains(water, point => point.Latitude is > 50.80 and < 50.87 && point.Longitude is > -1.40 and < -1.28);
            Assert.Contains(
                water.Zip(water.Skip(1)),
                segment => GeographicDistance.SegmentKilometers(new GeoPoint(40.6064, -74.0380), segment.First, segment.Second) < 1.5
            );
        }
        else if (arrivalLatitude < 0)
        {
            Assert.Equal(departure, reverse ? water[^1] : water[0]);
            // The historical Sydney directory alias resolves to its saved water approach.
            Assert.Equal(new GeoPoint(-33.854167, 151.2), reverse ? water[0] : water[^1]);
            Assert.Contains(
                water,
                point => point.Latitude is > -36.80 and < -36.76 && point.Longitude is > 174.81 and < 174.85
            );
            Assert.Contains(
                water,
                point => point.Latitude is > -33.842 and < -33.82 && point.Longitude is > 151.25 and < 151.31
            );
        }
        else
        {
            Assert.Contains(water, point => Math.Abs(point.Longitude) is > 160 and < 180 && point.Latitude > -40);
            Assert.DoesNotContain(water, point => point.Latitude < -45);
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(29.883333, 121.55, false)]
    [InlineData(29.883333, 121.55, true)]
    [InlineData(3, 101.4, false)]
    [InlineData(3, 101.4, true)]
    public async Task Audited_port_approach_returns_checked_water_geometry_within_calculation_budget(
        double latitude,
        double longitude,
        bool arrival
    ) {
        var network = Network.Value;
        var shore = network.Coastline!;
        var port = new GeoPoint(latitude, longitude);
        // Match RouteAudit's nearby offshore destination rather than substituting an easier route.
        var offshore = network.Coordinates
            .Where(point => network.ContainsNode(network.GetNode(point)))
            .Select(point => new { Point = point, Distance = GeographicDistance.Kilometers(port, point) })
            .Where(candidate => candidate.Distance >= 30)
            .OrderBy(candidate => candidate.Distance)
            .Take(300)
            .Select(candidate => candidate.Point)
            .First(shore.IsWater);
        offshore = offshore with { Longitude = ((offshore.Longitude + 540) % 360) - 180 };
        GeoPoint[] stops = arrival ? [offshore, port] : [port, offshore];
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var route = await new MaritimeRouteService(network).GetRouteAsync(stops, deadline.Token);

        deadline.Token.ThrowIfCancellationRequested();
        Assert.Equal(stops[0].Latitude, route.Points[0].Latitude);
        Assert.Equal(stops[0].Longitude, route.Points[0].Longitude);
        Assert.Equal(stops[^1].Latitude, route.Points[^1].Latitude);
        Assert.Equal(stops[^1].Longitude, route.Points[^1].Longitude);
        Assert.True(route.DistanceNauticalMiles > 0);
        for (var index = 1; index < route.Points.Count; index++)
        {
            var a = route.Points[index - 1];
            var b = route.Points[index];
            if (a.IsPortReference || b.IsPortReference)
            {
                // Only the terminal directory-to-water link may be schematic.
                Assert.True(arrival ? index == route.Points.Count - 1 : index == 1);
                continue;
            }
            Assert.True(shore.CanTravel(a, b), $"Land crossing: {a} → {b}");
        }
        Assert.Equal(GeographicDistance.NauticalMiles(route.Points), route.DistanceNauticalMiles!.Value, 6);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(25.016667, 55.05, 25.26525, 55.279, 25.119, 55.140, true)]
    [InlineData(33.766667, -118.183333, 33.33325, -118.0245, 33.737, -118.191, true)]
    [InlineData(9.35, -79.916667, 9.1075, -79.691, 9.304, -79.915, false)]
    [InlineData(32.083333, 118.75, 32.687, 121.2815, 32.28, 118.95, true)]
    [InlineData(32, 120.8, 32.687, 121.2815, 32.13, 120.85, true)]
    [InlineData(27.15, 56.2, 26.49525, 56.43825, 26.91, 56.10, true)]
    [InlineData(23.116667, 113.233333, 23.0305, 113.516, 23.057, 113.313, true)]
    [InlineData(51.9, 4.483333, 52.10975, 4.199875, 51.835, 4.045, true)]
    [InlineData(33.75, -118.25, 33.33325, -118.0245, 33.717, -118.231, true)]
    [InlineData(26.083333, 119.3, 25.7, 120, 26.072, 119.538, true)]
    [InlineData(24.883333, 118.6, 24.37025, 118.424, 24.864, 118.629, true)]
    [InlineData(8.95, -79.566667, 9.117082, -79.797674, 9.068, -79.661, true)]
    public async Task Satellite_audit_regressions_complete_in_both_directions(
        double portLatitude,
        double portLongitude,
        double offshoreLatitude,
        double offshoreLongitude,
        double landLatitude,
        double landLongitude,
        bool portReference
    ) {
        var port = new GeoPoint(portLatitude, portLongitude);
        var offshore = new GeoPoint(offshoreLatitude, offshoreLongitude);
        var land = new GeoPoint(landLatitude, landLongitude);
        var coastline = Network.Value.Coastline!;
        var router = MaritimeRouteService.CreateDefault();

        using var departureDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var departure = await router.GetRouteAsync([port, offshore], departureDeadline.Token);
        using var arrivalDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var arrival = await router.GetRouteAsync([offshore, port], arrivalDeadline.Token);

        Assert.Equal(port, departure.Points[0] with { IsPortReference = false });
        Assert.Equal(portReference, departure.Points[0].IsPortReference);
        Assert.Equal(offshore, departure.Points[^1]);
        Assert.Equal(departure.Points, arrival.Points.Reverse());
        Assert.Equal(departure.DistanceNauticalMiles!.Value, arrival.DistanceNauticalMiles!.Value, 6);
        var water = WaterRouteGeometry.Points(departure.Points);
        Assert.All(
            water.Zip(water.Skip(1)),
            segment =>
            {
                Assert.True(coastline.CanTravel(segment.First, segment.Second));
                Assert.True(GeographicDistance.SegmentKilometers(land, segment.First, segment.Second) > 0.15);
            }
        );
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(51.6095, -8.080749999999966)]
    [InlineData(51.87425, -7.841249999999945)]
    [InlineData(51.5925, -8.525750000000016)]
    public async Task Cobh_routes_reach_the_cruise_quay_without_crossing_Spike_Island(double offshoreLatitude, double offshoreLongitude)
    {
        var port = new GeoPoint(51.85, -8.3);
        var offshore = new GeoPoint(offshoreLatitude, offshoreLongitude);
        var spikeIsland = new GeoPoint(51.8359, -8.2824);
        var network = Network.Value;
        var coast = network.Coastline!;
        var router = new MaritimeRouteService(network);
        using var departureDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var departure = await router.GetRouteAsync([port, offshore], departureDeadline.Token);
        using var arrivalDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var arrival = await router.GetRouteAsync([offshore, port], arrivalDeadline.Token);

        Assert.Equal(port with { IsPortReference = true }, departure.Points[0]);
        Assert.Equal(offshore, departure.Points[^1]);
        Assert.Equal(departure.Points, arrival.Points.Reverse());
        var water = WaterRouteGeometry.Points(departure.Points);
        Assert.InRange(GeographicDistance.Kilometers(water[0], new GeoPoint(51.8477, -8.2998)), 0, 0.2);
        Assert.All(
            water.Zip(water.Skip(1)),
            segment =>
            {
                Assert.True(coast.CanTravel(segment.First, segment.Second));
                Assert.True(GeographicDistance.SegmentKilometers(spikeIsland, segment.First, segment.Second) > 0.1);
            }
        );
        Assert.False(coast.IsWater(spikeIsland));
        Assert.Equal(GeographicPlacement.Land, StrictGeography.Shared.ClassifyExact(spikeIsland));
        Assert.False(coast.CanTravel(new GeoPoint(51.8476912696601, -8.299755169979415), new GeoPoint(51.83175, -8.27625)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Yangtze_ports_share_the_river_without_an_offshore_detour()
    {
        var nanjing = new GeoPoint(32.083333, 118.75);
        var nantong = new GeoPoint(32, 120.8);
        var router = MaritimeRouteService.CreateDefault();
        var coast = Network.Value.Coastline!;

        using var departureDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var departure = await router.GetRouteAsync([nanjing, nantong], departureDeadline.Token);
        using var arrivalDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var arrival = await router.GetRouteAsync([nantong, nanjing], arrivalDeadline.Token);

        Assert.Equal(departure.Points, arrival.Points.Reverse());
        Assert.True(departure.Points[0].IsPortReference);
        Assert.True(departure.Points[^1].IsPortReference);
        var water = WaterRouteGeometry.Points(departure.Points);
        Assert.All(water, point => Assert.True(point.Longitude <= 120.8));
        Assert.All(water.Zip(water.Skip(1)), segment => Assert.True(coast.CanTravel(segment.First, segment.Second)));
    }
}
