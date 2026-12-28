using Passage.Routing.Approaches;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Xunit;

namespace Passage.Routing.Tests;

// Exercises the supported standalone routing contract without friend assembly access.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Contracts")]
public sealed class PublicRoutingContractTests
{
    [Xunit.Trait("Suite", "Contracts")]
    [Fact]
    public void Coordinate_legs_preserve_intermediate_stops_and_expose_water_geometry()
    {
        var standard = MaritimeRouteService.CreateDefault();
        Assert.Equal(standard.ValidationIdentity, MaritimeRouteService.CreateDefault(compareAlternativeRoutes: false).ValidationIdentity);
        Assert.NotEqual(standard.ValidationIdentity, MaritimeRouteService.CreateDefault(compareAlternativeRoutes: true).ValidationIdentity);
        IMaritimeRouteService router = standard;
        var start = RouteStop.Coordinate(-30, -140);
        var middle = RouteStop.Coordinate(-30, -139);
        var end = RouteStop.Coordinate(-30, -138);
        var result = router.CalculateRoute([start, middle, end]);

        Assert.Equal(2, result.Legs.Count);
        Assert.Equal(RoutingData.Version, result.DatasetVersion);
        Assert.StartsWith("sha256:", result.DatasetVersion);
        Assert.Equal(RoutingData.EngineVersion, result.EngineVersion);
        Assert.StartsWith("mvid:", result.EngineVersion);
        Assert.Equal(start, result.Legs[0].Departure);
        Assert.Equal(middle.Position, result.Legs[0].WaterPoints[^1]);
        Assert.Equal(middle.Position, result.Legs[1].WaterPoints[0]);
        Assert.Equal(end.Position, result.Legs[1].WaterPoints[^1]);
        Assert.Equal(result.Legs.Sum(leg => leg.DistanceNauticalMiles), result.DistanceNauticalMiles);
        foreach (var point in result.Legs.SelectMany(leg => leg.WaterPoints))
        {
            Assert.False(point.IsPortReference);
            Assert.False(point.IsCoordinateEndpoint);
        }
    }

    [Xunit.Trait("Suite", "Contracts")]
    [Theory]
    [InlineData(120, -60)]
    [InlineData(-60, 120)]
    public void Half_world_route_checks_the_returned_direction(double from, double to)
    {
        var router = MaritimeRouteService.CreateDefault();
        var geography = MaritimeGeography.Default;
        var result = router.CalculateRoute([RouteStop.Coordinate(-55, from), RouteStop.Coordinate(-55, to)]);
        var leg = Assert.Single(result.Legs);
        var points = leg.WaterPoints;
        Assert.Equal(new GeoPoint(-55, from), points[0]);
        Assert.Equal(new GeoPoint(-55, to), points[^1]);
        // The optional offshore detour may shorten checked chords without reversing their longitude direction.
        Assert.InRange(leg.DistanceNauticalMiles, 5900, 6210);
        for (var i = 1; i < points.Count; i++)
        {
            Assert.InRange(points[i].Latitude, -56, -54);
            Assert.True((points[i].Longitude - points[i - 1].Longitude) * (to - from) > 0);
            Assert.True(geography.CanTravel(points[i - 1], points[i]));
        }
    }

    [Xunit.Trait("Suite", "Contracts")]
    [Fact]
    public void Long_direct_route_preserves_the_checked_line_across_the_dateline()
    {
        var router = MaritimeRouteService.CreateDefault();
        var leg = Assert.Single(router.CalculateRoute([RouteStop.Coordinate(-55, 160), RouteStop.Coordinate(-55, -160)]).Legs);
        Assert.Equal(new GeoPoint(-55, 160), leg.WaterPoints[0]);
        Assert.Equal(new GeoPoint(-55, 200), leg.WaterPoints[^1]);
        Assert.InRange(leg.DistanceNauticalMiles, 1350, 1378);
        for (var i = 1; i < leg.WaterPoints.Count; i++)
        {
            Assert.True(MaritimeGeography.Default.CanTravel(leg.WaterPoints[i - 1], leg.WaterPoints[i]));
        }
    }

    [Xunit.Trait("Suite", "Contracts")]
    [Theory]
    [InlineData(95, -140)]
    [InlineData(-95, -140)]
    [InlineData(double.NaN, -140)]
    [InlineData(double.PositiveInfinity, -140)]
    [InlineData(double.NegativeInfinity, -140)]
    [InlineData(-30, double.NaN)]
    [InlineData(-30, double.PositiveInfinity)]
    [InlineData(-30, double.NegativeInfinity)]
    public void Port_geography_rejects_invalid_coordinates_in_either_endpoint(double latitude, double longitude)
    {
        var geography = MaritimeGeography.Default;
        var invalid = new GeoPoint(latitude, longitude);
        var water = new GeoPoint(-30, -139);

        Assert.False(geography.CanTravelPortRoute(invalid, water));
        Assert.False(geography.CanTravelPortRoute(water, invalid));
        Assert.False(geography.CanTravelPortRoute(invalid, invalid));
    }

    [Xunit.Trait("Suite", "Contracts")]
    [Fact]
    public void Port_geography_accepts_finite_unwrapped_offshore_longitudes()
    {
        var geography = MaritimeGeography.Default;
        var start = new GeoPoint(-30, 220);
        var end = new GeoPoint(-30, 221);

        Assert.True(geography.CanTravelPortRoute(start, end));
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Output_reference_flags_are_rejected_as_input()
    {
        var router = MaritimeRouteService.CreateDefault();
        var point = new GeoPoint(-30, -140) { IsPortReference = true };
        RouteStop[] stops = [new(point, RouteStopKind.Coordinate), RouteStop.Coordinate(-30, -139)];
        Assert.Throws<ArgumentException>(() => router.CalculateRoute(stops));
    }

    [Xunit.Trait("Suite", "Contracts")]
    [Fact]
    public void Explicit_terminal_identifier_uses_the_same_approach_for_a_different_directory_position()
    {
        var router = MaritimeRouteService.CreateDefault();
        var destination = RouteStop.Port(59.450128, 24.766676);
        var directory = RouteStop.Port(59.333333, 18.05);
        var guide = PortApproachCatalog.HarbourApproach(directory.Position)!;
        Assert.NotEmpty(guide);
        var canonical = router.CalculateRoute([directory, destination]);
        var requested = RouteStop.Port(59.334, 18.051, "SESTO-STADSGARDEN");
        var identified = router.CalculateRoute([requested, destination]);

        Assert.Equal(requested, identified.Legs[0].Departure);
        // Offshore refinement has a separate time budget on each call. Compare the complete mapped approach.
        Assert.Equal(directory.Position, PortApproachCatalog.ResolvePosition(requested));
        Assert.Equal(guide, canonical.Legs[0].WaterPoints.Take(guide.Count).ToArray());
        Assert.Equal(guide, identified.Legs[0].WaterPoints.Take(guide.Count).ToArray());
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Single_stop_is_rejected()
    {
        var router = MaritimeRouteService.CreateDefault();
        RouteStop[] stops = [RouteStop.Coordinate(-30, -140)];
        var error = Assert.Throws<MaritimeRouteUnavailableException>(() => router.CalculateRoute(stops));
        Assert.Equal(MaritimeRouteFailure.InsufficientStops, error.Reason);
    }
}
