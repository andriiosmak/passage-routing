using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

// Exercise both directions of the Gulf crossing with an exact offshore stop.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class GulfCrossingTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Tallinn_to_Helsinki_preserves_the_GPS_waypoint_in_both_directions()
    {
        var router = MaritimeRouteService.CreateIndexedDefault();
        var gps = RouteStop.Coordinate(59.8, 24.85);
        var tallinn = RouteStop.Port("EETLL");
        var helsinki = RouteStop.Port("FIHEL");
        var route = router.CalculateRoute([tallinn, gps, helsinki, gps, tallinn]);
        Assert.Equal(4, route.Legs.Count);
        foreach (var index in new[] { 1, 3 })
        {
            Assert.Equal(gps.Position, route.Legs[index - 1].WaterPoints[^1]);
            Assert.Equal(gps.Position, route.Legs[index].WaterPoints[0]);
        }
        Assert.All(route.Legs, leg => Assert.False(leg.ValidationUncertain));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Helsinki_to_Muuga_and_back_keeps_the_full_itinerary()
    {
        var router = MaritimeRouteService.CreateIndexedDefault();
        var gps = RouteStop.Coordinate(59.8, 24.85);
        var tallinn = RouteStop.Port("EETLL");
        var helsinki = RouteStop.Port("FIHEL");
        var route = router.CalculateRoute([tallinn, gps, helsinki, RouteStop.Port("EEMUG"), helsinki, gps, tallinn]);
        Assert.Equal(6, route.Legs.Count);
        Assert.All(route.Legs, leg => Assert.False(leg.ValidationUncertain));
    }
}
