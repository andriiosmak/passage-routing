using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Checks reviewed directory markers against terminal references and both route directions.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class ReviewedTerminalMarkerTests
{
    private static readonly Lazy<MaritimeNetwork> Network = new(MaritimeNetworkLoader.LoadDefault);

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("INNSA", 18.951430922, 72.9481374, 18.949444, 72.946667, 18.8535, 72.649)]
    [InlineData("CNLYG", 34.742410316, 119.454061125, 34.747778, 119.436667, 34.2995, 120.77625)]
    [InlineData("COCTG", 10.409804842, -75.540382811, 10.405833, -75.534167, 10.8915, -75.72875)]
    [InlineData("CAVAN", 49.291342393, -123.113350745, 49.288889, -123.095833, 49.07425, -123.37825)]
    [InlineData("SADMM", 26.496345315, 50.194575276, 26.505, 50.196944, 26.46125, 50.713)]
    [InlineData("USSEA", 47.599946403, -122.339766557, 47.583333, -122.342778, 47.32325, -122.4575)]
    public void Reviewed_marker_reaches_terminal_water(
        string code,
        double latitude,
        double longitude,
        double terminalLatitude,
        double terminalLongitude,
        double offshoreLatitude,
        double offshoreLongitude
    ) {
        var port = RouteStop.Port(latitude, longitude);
        var offshore = RouteStop.Port(offshoreLatitude, offshoreLongitude);
        var terminal = new GeoPoint(terminalLatitude, terminalLongitude);
        foreach (var reverse in new[] { false, true })
        {
            var route = new MaritimeRouteService(Network.Value).CalculateRoute(reverse ? [offshore, port] : [port, offshore]);
            var points = route.Legs.Single().WaterPoints;
            var endpoint = reverse ? points[^1] : points[0];
            Assert.InRange(GeographicDistance.Kilometers(endpoint, new GeoPoint(latitude, longitude)), 0, 0.1);
            Assert.InRange(GeographicDistance.Kilometers(endpoint, terminal), 0, 2);
            for (var i = 1; i < points.Count; i++)
            {
                Assert.True(Network.Value.Coastline!.CanTravel(points[i - 1], points[i]), $"{code}: land at {i}");
            }
        }
    }
}
