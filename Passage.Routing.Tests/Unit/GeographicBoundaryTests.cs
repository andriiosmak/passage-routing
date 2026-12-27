using NetTopologySuite.Geometries;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Xunit;

namespace Passage.Routing.Tests;

// Checks coordinate contracts and agreement between returned geometry and segment validation.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Unit")]
public sealed class GeographicBoundaryTests
{
    [Xunit.Trait("Suite", "Unit")]
    [Theory]
    [InlineData(-180, 0)]
    [InlineData(0, 180)]
    [InlineData(180, 0)]
    [InlineData(120, -60)]
    [InlineData(-60, 120)]
    [InlineData(480, 300)]
    [InlineData(-420, -240)]
    [InlineData(179, -179)]
    [InlineData(-179, 179)]
    [InlineData(180, -180)]
    [InlineData(179.999, -179.999)]
    [InlineData(179.999, -0.0009)]
    [InlineData(179.999, -0.0011)]
    public void Longitude_unwrapping_matches_checked_segments_in_both_directions(double from, double to)
    {
        AssertCheckedGeometry(new(10, from), new(20, to));
        AssertCheckedGeometry(new(20, to), new(10, from));
    }

    private static void AssertCheckedGeometry(GeoPoint start, GeoPoint end)
    {
        var output = Antimeridian.Unwrap([start, end]);
        var checkedSegments = new List<(Coordinate Start, Coordinate End)>();
        Assert.True(
            Antimeridian.CheckSegment(
                start,
                end,
                (a, b) =>
                {
                    checkedSegments.Add((a, b));
                    return true;
                }
            )
        );
        var outputDelta = output[1].Longitude - output[0].Longitude;
        var checkedDelta = checkedSegments.Sum(segment => segment.End.X - segment.Start.X);
        Assert.Equal(checkedDelta, outputDelta, 8);
        Assert.Equal(checkedDelta, Antimeridian.ShortestDelta(start.Longitude, end.Longitude), 8);
        Assert.InRange(outputDelta, -180, 180);
        // The checked pieces must cover the same continuous geometry, including the latitudes.
        double longitude = output[0].Longitude;
        double latitude = output[0].Latitude;
        foreach (var (a, b) in checkedSegments)
        {
            Assert.Equal(0, Antimeridian.Normalize(a.X - longitude), 8);
            Assert.Equal(latitude, a.Y, 8);
            longitude += b.X - a.X;
            latitude = b.Y;
        }
        Assert.Equal(output[1].Longitude, longitude, 8);
        Assert.Equal(output[1].Latitude, latitude, 8);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Theory]
    [InlineData(90.01, 0)]
    [InlineData(-90.01, 0)]
    [InlineData(0, 180.01)]
    [InlineData(0, -180.01)]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    public async Task Route_requests_share_the_same_coordinate_bounds(double latitude, double longitude)
    {
        var router = MaritimeRouteService.CreateDefault();
        var invalid = new GeoPoint(latitude, longitude);
        var valid = new GeoPoint(0, -140);

        Assert.Throws<ArgumentException>(() => router.CalculateRoute([RouteStop.Port(latitude, longitude), RouteStop.Port(0, -140)]));
        Assert.Throws<ArgumentException>(() => router.CalculateRoute([RouteStop.Coordinate(latitude, longitude), RouteStop.Coordinate(0, -140)]));
        await Assert.ThrowsAsync<ArgumentException>(() => router.GetRouteAsync([invalid, valid], default));
        Assert.Throws<ArgumentException>(() => MaritimeGeography.Default.ValidateRouteInputs([invalid, valid]));
    }

    [Xunit.Trait("Suite", "Unit")]
    [Theory]
    [InlineData(179.5, -179.5)]
    [InlineData(-179.5, 179.5)]
    [InlineData(180, -179.5)]
    [InlineData(-180, 179.5)]
    public void Offshore_dateline_routes_preserve_endpoints_and_continuity(double from, double to)
    {
        var router = MaritimeRouteService.CreateDefault();
        var geography = MaritimeGeography.Default;
        var result = router.CalculateRoute([RouteStop.Coordinate(0, from), RouteStop.Coordinate(0, to)]);
        var leg = Assert.Single(result.Legs);
        var points = leg.WaterPoints;

        Assert.Equal(0, Antimeridian.Normalize(points[0].Longitude - from), 8);
        Assert.Equal(0, Antimeridian.Normalize(points[^1].Longitude - to), 8);
        Assert.Equal(0, points[0].Latitude);
        Assert.Equal(0, points[^1].Latitude);
        Assert.True(double.IsFinite(leg.DistanceNauticalMiles) && leg.DistanceNauticalMiles > 0);
        for (var i = 1; i < points.Count; i++)
        {
            Assert.False(points[i].IsPortReference);
            Assert.InRange(Math.Abs(points[i].Longitude - points[i - 1].Longitude), 0, 180);
            Assert.True(geography.CanTravel(points[i - 1], points[i]));
        }
    }
}
