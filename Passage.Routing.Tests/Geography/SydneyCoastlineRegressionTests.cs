using GeoPoint = Passage.Routing.Contracts.GeoPoint;
using NetTopologySuite.Geometries;
using Passage.Routing.Coastal;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Uses independent CBD control locations so a route cannot pass merely by agreeing with a defective land mask.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Geography")]
public sealed class SydneyCoastlineRegressionTests
{
    private static readonly Lazy<MaritimeNetwork> Network = new(MaritimeNetworkLoader.LoadDefault);

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(-33.8625, 151.204477)]
    [InlineData(-33.8575, 151.20749)]
    [InlineData(-33.855, 151.21)]
    [InlineData(-33.84894, 151.2688)]
    [InlineData(-33.8456, 151.2833)]
    public void Known_Sydney_CBD_land_is_not_classified_as_water(double latitude, double longitude)
    {
        Assert.False(Network.Value.Coastline!.IsWater(new(latitude, longitude)));
        Assert.Equal(GeographicPlacement.Land, StrictGeography.Shared.ClassifyExact(new(latitude, longitude)));
    }

    [Xunit.Trait("Suite", "Geography")]
    [Fact]
    public void Previously_returned_cross_CBD_segment_is_not_traversable()
    {
        Assert.False(
            Network.Value.Coastline!.CanTravel(new(-33.8625, 151.2014610577453), new(-33.8625, 151.20447660261655))
        );
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sydney_Auckland_route_rounds_Barangaroo_and_never_intersects_the_CBD_control_area(bool arrival)
    {
        var sydney = new GeoPoint(-33.866667, 151.2);
        var auckland = new GeoPoint(-36.83851, 174.77164);
        var route = await new MaritimeRouteService(Network.Value).GetRouteAsync(
            arrival ? [auckland, sydney] : [sydney, auckland],
            default
        );
        var points = arrival ? route.Points.Reverse().ToArray() : route.Points.ToArray();
        Assert.Equal(sydney with { IsPortReference = true }, points[0]);
        Assert.Equal(new GeoPoint(-33.854167, 151.2), points[1]);
        var factory = new GeometryFactory();
        // A small interior land rectangle around the confirmed false-water CBD vertex,
        // deliberately independent of the bundled polygons and their classification.
        var cbd = factory.CreatePolygon(
            [new(151.2044, -33.8626), new(151.2046, -33.8626), new(151.2046, -33.8624), new(151.2044, -33.8624), new(151.2044, -33.8626)]
        );
        for (var index = 1; index < points.Length; index++)
        {
            var a = points[index - 1];
            var b = points[index];
            var segment = factory.CreateLineString([new(a.Longitude, a.Latitude), new(b.Longitude, b.Latitude)]);
            Assert.False(cbd.Intersects(segment), $"Sydney CBD crossing: {a} → {b}");
        }
        // The first eastward crossing of this meridian must be in the harbour north
        // of Barangaroo, not a shortcut from Darling Harbour through the peninsula.
        var crossingIndex = Enumerable.Range(1, points.Length - 1)
            .First(index => points[index - 1].Longitude <= 151.2045 && points[index].Longitude > 151.2045);
        var before = points[crossingIndex - 1];
        var after = points[crossingIndex];
        var crossingLatitude = before.Latitude + (after.Latitude - before.Latitude) *
            (151.2045 - before.Longitude) / (after.Longitude - before.Longitude);
        Assert.True(crossingLatitude > -33.8565, $"Crossed east through Barangaroo at latitude {crossingLatitude}.");
        Assert.Contains(points, point => point.Latitude > -33.842 && point.Longitude is > 151.25 and < 151.31);
    }
}
