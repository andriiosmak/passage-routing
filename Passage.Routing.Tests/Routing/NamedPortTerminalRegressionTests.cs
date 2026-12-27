using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Replays routes that failed to reach the named harbour in the random voyage audit.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class NamedPortTerminalRegressionTests
{
    private static readonly GeoPoint Boston = new(42.35, -71.05);

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(42.35425, -70.6925, true, false)]
    [InlineData(42.35425, -70.6925, true, true)]
    [InlineData(21.483333, 39.183333, false, false)]
    [InlineData(21.483333, 39.183333, false, true)]
    public async Task Boston_reaches_the_inner_harbour(
        double partnerLatitude,
        double partnerLongitude,
        bool isCoordinate,
        bool inbound
    ) {
        var network = MaritimeNetworkLoader.LoadDefault();
        var partner = new GeoPoint(partnerLatitude, partnerLongitude) { IsCoordinateEndpoint = isCoordinate };
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var route = await new MaritimeRouteService(network).GetRouteAsync(
            inbound ? [partner, Boston] : [Boston, partner],
            budget.Token
        );
        budget.Token.ThrowIfCancellationRequested();

        var water = WaterRouteGeometry.Points(route.Points);
        Assert.True(water.Count >= 2);
        var bostonEnd = inbound ? water[^1] : water[0];
        Assert.InRange(bostonEnd.Latitude, 42.34, 42.37);
        Assert.InRange(bostonEnd.Longitude, -71.06, -71.01);
        Assert.Contains(
            water.Zip(water.Skip(1)),
            leg => GeographicDistance.SegmentKilometers(new GeoPoint(42.34, -70.97), leg.First, leg.Second) < 3
        );
        foreach (var (a, b) in water.Zip(water.Skip(1)))
        {
            var valid = isCoordinate ? StrictGeography.Shared.CanTravel(a, b) : network.Coastline!.CanTravel(a, b);
            Assert.True(valid, $"Invalid water segment {a} to {b}");
        }
        if (isCoordinate)
        {
            var coordinate = inbound ? water[0] : water[^1];
            Assert.Equal(partner.Latitude, coordinate.Latitude);
            Assert.Equal(partner.Longitude, coordinate.Longitude, 8);
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(18.466667, -66.116667, 18.6795, -66.19925, false)]
    [InlineData(18.466667, -66.116667, 18.6795, -66.19925, true)]
    [InlineData(-33.916667, 18.416667, -33.876, 18.424, false)]
    [InlineData(-33.916667, 18.416667, -33.876, 18.424, true)]
    [InlineData(22.616667, 120.25, 22.45575, 119.75325, false)]
    [InlineData(22.616667, 120.25, 22.45575, 119.75325, true)]
    public async Task Mixed_route_is_unavailable_unless_its_water_line_reaches_the_named_harbour(
        double portLatitude,
        double portLongitude,
        double coordinateLatitude,
        double coordinateLongitude,
        bool inbound
    ) {
        var port = new GeoPoint(portLatitude, portLongitude);
        var coordinate = new GeoPoint(coordinateLatitude, coordinateLongitude) { IsCoordinateEndpoint = true };
        var router = MaritimeRouteService.CreateDefault();
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        MaritimeRouteResult route;
        try
        {
            route = await router.GetRouteAsync(inbound ? [coordinate, port] : [port, coordinate], budget.Token);
        }
        catch (MaritimeRouteUnavailableException error)
        {
            Assert.Equal(MaritimeRouteFailure.ValidationUncertain, error.Reason);
            return;
        }

        budget.Token.ThrowIfCancellationRequested();
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.True(water.Count >= 2);
        var portEnd = inbound ? water[^1] : water[0];
        var coordinateEnd = inbound ? water[0] : water[^1];
        Assert.InRange(GeographicDistance.Kilometers(port, portEnd), 0, 4);
        Assert.Equal(coordinateLatitude, coordinateEnd.Latitude);
        Assert.Equal(coordinateLongitude, coordinateEnd.Longitude, 8);
        foreach (var (a, b) in water.Zip(water.Skip(1)))
        {
            Assert.True(StrictGeography.Shared.CanTravel(a, b), $"Invalid water segment {a} to {b}");
        }
    }
}
