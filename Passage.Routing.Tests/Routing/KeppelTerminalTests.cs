using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Checks the Keppel terminal endpoint and its water approach in both directions.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class KeppelTerminalTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Keppel_uses_the_terminal_waterfront(bool reverse, bool legacy)
    {
        var network = MaritimeNetworkLoader.LoadDefault();
        var terminal = legacy ? RouteStop.Port(1.283333, 103.85) : RouteStop.Port(1.2655, 103.837);
        var offshore = RouteStop.Port(1.25225, 103.85325);
        var route = new MaritimeRouteService(network).CalculateRoute(reverse ? [offshore, terminal] : [terminal, offshore]);
        var water = route.Legs.Single().WaterPoints;
        var ordered = (reverse ? water.Reverse() : water).ToArray();
        Assert.InRange(GeographicDistance.Kilometers(ordered[0], new GeoPoint(1.2655, 103.837)), 0, 0.05);
        var exit = Array.FindIndex(
            ordered,
            point => GeographicDistance.Kilometers(point, new GeoPoint(1.25225, 103.85325)) < 0.05
        );
        Assert.True(exit > 0, "The route must reach the Keppel Harbour exit.");
        var approachLength = Enumerable.Range(1, exit)
            .Sum(i => GeographicDistance.Kilometers(ordered[i - 1], ordered[i]));
        var directLength = GeographicDistance.Kilometers(ordered[0], ordered[exit]);
        Assert.True(approachLength < directLength * 1.25, "The terminal approach must not double back.");
        for (var i = 1; i < ordered.Length; i++)
        {
            Assert.True(network.Coastline!.CanTravel(ordered[i - 1], ordered[i]), $"Land crossing at {i}");
        }
    }
}
