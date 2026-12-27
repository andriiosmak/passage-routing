using NetTopologySuite.Geometries;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Replays the failed Stockholm route and verifies that the public geometry reaches Stadsgården via the eastern fairway.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class StockholmApproachRegressionTests
{
    private static readonly GeoPoint Directory = new(59.333333, 18.05);
    private static readonly GeoPoint CorrectedDirectory = new(59.3168, 18.10425);
    private static readonly GeoPoint StadsgardenBerth = new(59.3158333, 18.10425);
    private static readonly GeoPoint Fjaderholmarna = new(59.33525, 18.198);

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(59.4, 19.0, true, false, false)]
    [InlineData(59.4, 19.0, true, false, true)]
    [InlineData(59.4, 19.0, true, true, false)]
    [InlineData(59.4, 19.0, true, true, true)]
    // Tallinn's Vanasadam coordinates from the WorldPorts20261002 seed.
    [InlineData(59.450128, 24.766676, false, false, false)]
    [InlineData(59.450128, 24.766676, false, false, true)]
    public async Task Stockholm_public_route_reaches_the_berth_via_the_eastern_fairway(
        double partnerLatitude,
        double partnerLongitude,
        bool offshore,
        bool mixed,
        bool inbound
    ) {
        var partner = new GeoPoint(partnerLatitude, partnerLongitude) { IsCoordinateEndpoint = mixed };
        var network = MaritimeNetworkLoader.LoadDefault();
        var coastline = network.Coastline!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        MaritimeRouteResult route;
        try
        {
            route = await new MaritimeRouteService(network).GetRouteAsync(
                inbound ? [partner, Directory] : [Directory, partner],
                deadline.Token
            );
        }
        catch (MaritimeRouteUnavailableException error) when (mixed)
        {
            // Exact coordinate journeys require conservative clearance across the entire fairway.
            Assert.Equal(MaritimeRouteFailure.ValidationUncertain, error.Reason);
            return;
        }
        deadline.Token.ThrowIfCancellationRequested();
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.True(water.Count >= 2);
        var marker = inbound ? route.Points[^1] : route.Points[0];
        var terminal = inbound ? water[^1] : water[0];
        Assert.Equal(Directory.Latitude, marker.Latitude, 8);
        Assert.Equal(Directory.Longitude, marker.Longitude, 8);
        Assert.True(marker.IsPortReference);
        Assert.InRange(GeographicDistance.Kilometers(StadsgardenBerth, terminal), 0, 0.7);
        Assert.Contains(
            water.Zip(water.Skip(1)),
            segment => GeographicDistance.SegmentKilometers(Fjaderholmarna, segment.First, segment.Second) <= 1
        );

        var partnerMarker = inbound ? route.Points[0] : route.Points[^1];
        var partnerEnd = inbound ? water[0] : water[^1];
        Assert.Equal(partner.Latitude, partnerMarker.Latitude, 8);
        Assert.Equal(partner.Longitude, partnerMarker.Longitude, 8);
        if (offshore)
        {
            Assert.False(partnerMarker.IsPortReference);
            Assert.Equal(partner.Latitude, partnerEnd.Latitude, 8);
            Assert.Equal(partner.Longitude, partnerEnd.Longitude, 8);
        }
        else
        {
            Assert.InRange(GeographicDistance.Kilometers(partner, partnerEnd), 0, 2);
        }
        Assert.All(water, point => Assert.True(coastline.IsWater(point), $"Stockholm route point on land: {point}"));
        for (var index = 1; index < water.Count; index++)
        {
            var start = water[index - 1];
            var end = water[index];
            Assert.True(coastline.CanTravel(start, end), $"Stockholm route crosses land between {start} and {end}.");
            if (mixed)
            {
                Assert.True(StrictGeography.Shared.CanTravel(start, end), $"Stockholm segment fails strict clearance: {start} → {end}.");
            }
        }
        // The original eastern graph connection crossed these independently mapped islands.
        var factory = new GeometryFactory();
        var line = factory.CreateLineString(water.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray());
        Assert.False(line.Intersects(factory.ToGeometry(new Envelope(19.010385, 19.010585, 59.400955, 59.401155))));
        Assert.False(line.Intersects(factory.ToGeometry(new Envelope(19.002870, 19.003070, 59.400198, 59.400398))));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stockholm_corrected_directory_keeps_the_harbour_water_endpoint(bool inbound)
    {
        var partner = new GeoPoint(59.4, 19.0);
        var network = MaritimeNetworkLoader.LoadDefault();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var route = await new MaritimeRouteService(network).GetRouteAsync(
            inbound ? [partner, CorrectedDirectory] : [CorrectedDirectory, partner],
            deadline.Token
        );
        deadline.Token.ThrowIfCancellationRequested();
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(CorrectedDirectory, inbound ? water[^1] : water[0]);
        Assert.Equal(partner, inbound ? water[0] : water[^1]);
        Assert.DoesNotContain(route.Points, point => point.IsPortReference);
    }
}
