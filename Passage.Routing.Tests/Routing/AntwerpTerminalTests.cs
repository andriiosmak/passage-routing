using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Verifies the Antwerp directory marker and legacy alias reach the Noordzee terminal waterfront.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class AntwerpTerminalTests
{
    private static readonly Lazy<MaritimeNetwork> Network = new(MaritimeNetworkLoader.LoadDefault);

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Antwerp_reaches_Noordzee_terminal(bool reverse, bool legacy)
    {
        var port = legacy ? RouteStop.Port(51.216667, 4.4) : RouteStop.Port(51.3501, 4.265278);
        var partner = RouteStop.Port(51.90365, 4.47762);
        var route = new MaritimeRouteService(Network.Value).CalculateRoute(reverse ? [partner, port] : [port, partner]);
        var water = route.Legs.Single().WaterPoints;
        var approach = (reverse ? water.Reverse() : water).Take(2).ToArray();
        Assert.InRange(GeographicDistance.Kilometers(approach[0], new GeoPoint(51.3501, 4.265278)), 0, 0.05);
        Assert.True(Network.Value.Coastline!.CanTravel(approach[0], approach[1]));
    }
}
