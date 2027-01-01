using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Checks the public water endpoint and known shoreline obstructions for the next container-port batch.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class ContainerPortApproachTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Puerto_Barrios_uses_the_harbour_fairway_and_bypasses_the_reef(bool inbound)
    {
        var port = new GeoPoint(15.733333, -88.6);
        var offshore = new GeoPoint(16.25, -87.79775);
        var berth = new GeoPoint(15.7366, -88.6098);
        var fairway = new GeoPoint(15.77, -88.608);
        var shoalBypass = new GeoPoint(15.9, -88.699);
        var reefBypass = new GeoPoint(15.925, -88.27);
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;

        GeoPoint[] stops = inbound ? [offshore, port] : [port, offshore];
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, deadline.Token);
        var water = WaterRouteGeometry.Points(result.Points);
        var portEnd = inbound ? water[^1] : water[0];
        var segments = water.Zip(water.Skip(1)).ToArray();

        Assert.InRange(GeographicDistance.Kilometers(portEnd, berth), 0, 0.15);
        Assert.InRange(GeographicDistance.Kilometers(inbound ? water[0] : water[^1], offshore), 0, 0.001);
        Assert.Contains(segments, edge => GeographicDistance.SegmentKilometers(fairway, edge.First, edge.Second) < 0.10);
        Assert.Contains(segments, edge => GeographicDistance.SegmentKilometers(shoalBypass, edge.First, edge.Second) < 0.40);
        Assert.Contains(segments, edge => GeographicDistance.SegmentKilometers(reefBypass, edge.First, edge.Second) < 0.50);
        Assert.All(segments, edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("TWKEL", 25.133333, 121.766667, 25.78525, 121.66824999999994, 25.151, 121.7528, 25.15522, 121.75281)]
    [InlineData("TWTXG", 24.3, 120.5, 24.6335, 120, 24.2515888, 120.5049831)]
    [InlineData("JPHKT", 33.6, 130.4, 34.018, 130.83000000000004, 33.65, 130.39)]
    [InlineData("USPEF", 26.1, -80.116667, 26.1, -79.78, 26.0885, -80.1185)]
    [InlineData("ESLPA", 28.15, -15.416667, 28.371, -15.105749999999944, 28.1385, -15.41, 28.13627, -15.41416)]
    [InlineData("JPMOJ", 33.95, 130.966667, 34.1355, 130.63874999999996, 33.9688, 131.009)]
    [InlineData("MACAS", 33.6, -7.616667, 34.035625, -7.860374999999976, 33.6146, -7.598)]
    [InlineData("LTKLJ", 55.716667, 21.116667, 55.973625, 20.966125000000034, 55.665, 21.145)]
    [InlineData("TWTPE", 25.183333, 121.4, 25.78525, 121.66824999999994, 25.1575, 121.367)]
    [InlineData("VNDAD", 16.1, 108.216667, 16.1, 109, 16.123, 108.21, 16.14748, 108.23257)]
    [InlineData("ILHFA", 32.816667, 35.0, 32.7665, 34.67224999999996, 32.823, 35.0145, 32.82142, 35.00091)]
    [InlineData("CRPMN", 10.0, -83.083333, 10.64175, -83.04525000000001, 10.0151, -83.0924)]
    [InlineData("IDSRG", -6.95, 110.416667, -6.12925, 109.27949999999998, -6.941, 110.4217, -6.94688, 110.41568)]
    [InlineData("IEMTL", 53.35, -6.25, 53.6055, -6.06574999999998, 53.34422, -6.209, 53.35365, -6.21418)]
    [InlineData("PTLEI", 41.183333, -8.7, 41.252, -9.04774999999995, 41.1775, -8.70645, 41.17515, -8.70898)]
    [InlineData("THSBP", 13.133333, 100.883333, 13.52075, 100.602, 13.1365, 100.8754, 13.17383, 100.82895)]
    [InlineData("JPSMZ", 35.016667, 138.5, 35, 139.3, 35.016667, 138.5, 34.6581137, 138.9899566)]
    [InlineData("GBLGP", 51.504326459607206, 0.5059080374282731, 51.50375, 0.82625, 51.504326459607206, 0.5059080374282731)]
    [InlineData("IDGRE", -7.15, 112.65, -6.85, 112.65, -7.154, 112.6651, -7.14466, 112.65316)]
    public async Task Reaches_the_sampled_container_approach_and_clears_obstructions_in_both_directions(
        string unlocode,
        double portLatitude,
        double portLongitude,
        double offshoreLatitude,
        double offshoreLongitude,
        double harbourLatitude,
        double harbourLongitude,
        double? obstructionLatitude = null,
        double? obstructionLongitude = null
    ) {
        var port = new GeoPoint(portLatitude, portLongitude);
        var offshore = new GeoPoint(offshoreLatitude, offshoreLongitude);
        var harbour = new GeoPoint(harbourLatitude, harbourLongitude);
        var router = MaritimeRouteService.CreateDefault();
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;

        foreach (var inbound in new[] { true, false })
        {
            GeoPoint[] stops = inbound ? [offshore, port] : [port, offshore];
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var result = await router.GetRouteAsync(stops, deadline.Token);
            var water = WaterRouteGeometry.Points(result.Points);
            Assert.True(water.Count >= 2, unlocode);
            var portEnd = inbound ? water[^1] : water[0];
            var offshoreEnd = inbound ? water[0] : water[^1];
            Assert.InRange(GeographicDistance.Kilometers(portEnd, harbour), 0, 0.25);
            Assert.InRange(GeographicDistance.Kilometers(offshoreEnd, offshore), 0, 0.001);
            foreach (var (first, second) in water.Zip(water.Skip(1)))
            {
                Assert.True(coastline.CanTravel(first, second), unlocode);
                if (obstructionLatitude is double latitude && obstructionLongitude is double longitude)
                {
                    var obstruction = new GeoPoint(latitude, longitude);
                    Assert.True(GeographicDistance.SegmentKilometers(obstruction, first, second) > 0.025, unlocode);
                }
            }
        }
    }
}
