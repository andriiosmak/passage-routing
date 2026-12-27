using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Preserves the Port Nou water endpoint and the southern harbour entrance for existing and corrected pins.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class BarcelonaTerminalTests
{
    private static readonly Lazy<MaritimeNetwork> Network = new(MaritimeNetworkLoader.LoadDefault);

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Barcelona_reaches_Port_Nou_without_the_attachment_detour(bool reverse, bool legacy)
    {
        var anchor = new GeoPoint(41.34897493, 2.168228089);
        var port = legacy ? RouteStop.Port(41.35, 2.166667) : RouteStop.Port(anchor.Latitude, anchor.Longitude);
        var offshore = RouteStop.Port(41.22675, 2.4945);
        var route = new MaritimeRouteService(Network.Value).CalculateRoute(reverse ? [offshore, port] : [port, offshore]);
        var water = route.Legs.Single().WaterPoints;
        var ordered = (reverse ? water.Reverse() : water).ToArray();
        Assert.InRange(GeographicDistance.Kilometers(ordered[0], anchor), 0, 0.05);
        var exit = Array.FindIndex(
            ordered,
            point => GeographicDistance.Kilometers(point, new GeoPoint(41.30897493, 2.181548995)) < 0.05
        );
        Assert.True(exit > 0, "The route must pass the southern harbour entrance.");
        var length = Enumerable.Range(1, exit).Sum(i => GeographicDistance.Kilometers(ordered[i - 1], ordered[i]));
        Assert.InRange(length, 0, GeographicDistance.Kilometers(anchor, ordered[exit]) * 1.2);
        for (var i = 1; i < ordered.Length; i++)
        {
            Assert.True(Network.Value.Coastline!.CanTravel(ordered[i - 1], ordered[i]), $"Land at {i}");
        }
    }
}
