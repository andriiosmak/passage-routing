using NetTopologySuite.Geometries;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Xunit;

namespace Passage.Routing.Tests;

// Checks that disconnected mapped-water anchoring can recover without relaxing water or coordinate rules.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class CoastalAnchorRetryTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Disconnected_mapped_water_retries_the_sea_shore_with_only_a_terminal_reference(bool arrival)
    {
        var coast = CoastWithIsolatedWater();
        var port = new GeoPoint(0, 0.009);
        var offshore = new GeoPoint(0, 0.011);
        var preferred = coast.ResolvePort(port);
        Assert.InRange(preferred.Longitude, 0.0092, 0.0093);
        Assert.False(coast.CanTravel(preferred, offshore));

        var points = new CoastalRouteRefiner(coast).Refine(
            [],
            arrival ? offshore : port,
            arrival ? port : offshore,
            default
        );

        var referenceIndex = arrival ? points.Count - 1 : 0;
        Assert.Equal(port with { IsPortReference = true }, points[referenceIndex]);
        Assert.Single(points, point => point.IsPortReference);
        Assert.Equal(offshore, arrival ? points[0] : points[^1]);
        var waterPoints = points.Where(point => !point.IsPortReference).ToArray();
        Assert.All(waterPoints, point => Assert.True(point.Longitude > 0.01));
        for (var index = 1; index < waterPoints.Length; index++)
        {
            Assert.True(coast.CanTravel(waterPoints[index - 1], waterPoints[index]));
        }
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Selected_land_coordinate_is_rejected_instead_of_reanchored(bool arrival)
    {
        var coast = CoastWithIsolatedWater();
        var selected = new GeoPoint(0, 0.009);
        var offshore = new GeoPoint(0, 0.011);

        var exception = Assert.Throws<MaritimeRouteUnavailableException>(
            () => new CoastalRouteRefiner(coast).Refine(
                [],
                arrival ? offshore : selected,
                arrival ? selected : offshore,
                default,
                startIsCoordinate: !arrival,
                endIsCoordinate: arrival
            )
        );

        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, exception.Reason);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Isolated_water_coordinate_cannot_be_relocated_to_make_an_unavailable_route_succeed()
    {
        var coast = CoastWithIsolatedWater();
        var selected = new GeoPoint(0, 0.00925);
        var offshore = new GeoPoint(0, 0.011);
        Assert.True(coast.IsWater(selected));
        Assert.False(coast.CanTravel(selected, offshore));

        var exception = Assert.Throws<MaritimeRouteUnavailableException>(
            () => new CoastalRouteRefiner(coast).Refine([], selected, offshore, default, startIsCoordinate: true)
        );

        Assert.Equal(MaritimeRouteFailure.NoPath, exception.Reason);
    }

    private static Coastline CoastWithIsolatedWater()
    {
        var factory = new GeometryFactory();
        var land = factory.CreatePolygon([new(-0.01, -0.01), new(0.01, -0.01), new(0.01, 0.01), new(-0.01, 0.01), new(-0.01, -0.01)]);
        var isolatedWater = factory.CreatePolygon(
            [new(0.0092, -0.00002), new(0.0093, -0.00002), new(0.0093, 0.00002), new(0.0092, 0.00002), new(0.0092, -0.00002)]
        );
        return new Coastline([land], [isolatedWater]);
    }
}
