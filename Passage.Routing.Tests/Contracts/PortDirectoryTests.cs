using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

// Checks the public code lookup against the imported directory.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Contracts")]
public sealed class PortDirectoryTests
{
    [Xunit.Trait("Suite", "Contracts")]
    [Theory]
    [InlineData("NLRTM", 51.9038801, 4.4785846)]
    [InlineData("NLMSV", 51.9593797, 4.0524363)]
    [InlineData("NLEUR", 51.9527, 4.144)]
    public void Rotterdam_harbours_resolve_to_distinct_water_positions(string code, double latitude, double longitude)
    {
        Assert.Equal(new GeoPoint(latitude, longitude), RouteStop.Port(code).Position);
    }

    [Xunit.Trait("Suite", "Contracts")]
    [Fact]
    public void Latvian_ports_use_the_reviewed_water_points()
    {
        var router = MaritimeRouteService.CreateIndexedDefault();
        foreach (var (origin, destination) in new[] { ("LVLPX", "LVVNT"), ("LVRIX", "LVSAL") })
        {
            var start = RouteStop.Port(origin);
            var end = RouteStop.Port(destination);
            var leg = router.CalculateRoute([start, end]).Legs.Single();
            Assert.Equal(start.Position, leg.WaterPoints[0]);
            Assert.Equal(end.Position, leg.WaterPoints[^1]);
            Assert.Equal(RouteValidationStatus.IndexedClear, leg.ValidationStatus);
        }
    }

    [Xunit.Trait("Suite", "Contracts")]
    [Fact]
    public void Five_ports_produce_four_ordered_legs()
    {
        var router = MaritimeRouteService.CreateIndexedDefault();
        string[] codes = ["SESTO", "EETLL", "FIHEL", "EEMUG", "FIKTK"];
        var stops = codes.Select(code => RouteStop.Port(code)).ToArray();
        CheckLegs(router, stops);
    }

    [Xunit.Trait("Suite", "Contracts")]
    [Fact]
    public void Six_stops_preserve_repeated_port_visits()
    {
        var router = MaritimeRouteService.CreateIndexedDefault();
        var tallinn = RouteStop.Port("EETLL");
        var helsinki = RouteStop.Port("FIHEL");
        CheckLegs(router, [tallinn, helsinki, tallinn, helsinki, tallinn, helsinki]);
    }

    [Xunit.Trait("Suite", "Contracts")]
    [Fact]
    public void Seven_mixed_stops_keep_the_exact_crossing_waypoint()
    {
        var router = MaritimeRouteService.CreateIndexedDefault();
        var waypoint = RouteStop.Coordinate(38.68090784903967, -9.201102605223568);
        var lisbon = RouteStop.Port("PTLIS");
        var route = CheckLegs(router, [lisbon, waypoint, lisbon, waypoint, lisbon, waypoint, lisbon]);
        foreach (var index in new[] { 1, 3, 5 })
        {
            Assert.Equal(waypoint.Position, route.Legs[index - 1].WaterPoints[^1]);
            Assert.Equal(waypoint.Position, route.Legs[index].WaterPoints[0]);
        }
    }

    [Xunit.Trait("Suite", "Contracts")]
    [Fact]
    public void Twelve_exact_stops_preserve_every_leg()
    {
        var router = MaritimeRouteService.CreateIndexedDefault();
        var stops = Enumerable.Range(0, 12).Select(i => RouteStop.Coordinate(-30, -140 + i)).ToArray();
        CheckLegs(router, stops);
    }

    private static CalculatedRoute CheckLegs(IMaritimeRouteService router, RouteStop[] stops)
    {
        var route = router.CalculateRoute(stops);
        Assert.Equal(stops.Length - 1, route.Legs.Count);
        for (var i = 0; i < route.Legs.Count; i++)
        {
            var leg = route.Legs[i];
            Assert.Equal(stops[i], leg.Departure);
            Assert.Equal(stops[i + 1], leg.Arrival);
            Assert.True(leg.DistanceNauticalMiles > 0);
            Assert.False(leg.ValidationUncertain);
        }
        Assert.Equal(route.Legs.Sum(leg => leg.DistanceNauticalMiles), route.DistanceNauticalMiles);
        return route;
    }

    [Xunit.Trait("Suite", "Contracts")]
    [Theory]
    [InlineData("SGSIN", 1.2549245, 103.7802752)]
    [InlineData("SGKEP", 1.2655, 103.837)]
    [InlineData("INKRI", 14.2495041, 80.1264043)]
    [InlineData("INKTP", 13.306944444, 80.352222222)]
    [InlineData("USPIE", 27.766667, -82.616667)]
    [InlineData("RULED", 59.8806316, 30.2182511)]
    [InlineData("GBLON", 51.46550716729209, 0.25559868597375646)]
    [InlineData("AUSYD", -33.854167, 151.2)]
    [InlineData("CA345", 46.733333, -84.5)]
    public void Code_resolves_to_the_stored_port(string code, double latitude, double longitude)
    {
        Assert.Equal(RouteStop.Port(latitude, longitude), RouteStop.Port(code));
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Theory]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData("AUSYD\n")]
    [InlineData("AuSYD")]
    [InlineData("AUS0D")]
    [InlineData("AUS1D")]
    [InlineData("AU\0YD")]
    [InlineData("АUSYD")]
    [InlineData("Sydney")]
    [InlineData("Tokyo Ko")]
    [InlineData("!@#$%")]
    [InlineData("")]
    [InlineData("ausyd")]
    [InlineData(" AUSYD")]
    [InlineData("AUSYD ")]
    [InlineData("AUSY")]
    [InlineData("AUSYDD")]
    [InlineData("A1SYD")]
    [InlineData("AU-SY")]
    [InlineData("AU01X")]
    public void Rejects_malformed_codes(string code) =>
        Assert.Equal("portCode", Assert.Throws<ArgumentException>(() => RouteStop.Port(code)).ParamName);

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Rejects_null_code() =>
        Assert.Equal("portCode", Assert.Throws<ArgumentNullException>(() => RouteStop.Port(null!)).ParamName);

    [Xunit.Trait("Suite", "Contracts")]
    [Fact]
    public void Coordinate_identifier_is_metadata() =>
        Assert.Equal(RouteStop.Port(12, 34) with { PortIdentifier = "Sydney" }, RouteStop.Port(12, 34, "Sydney"));

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Rejects_unknown_codes() =>
        Assert.Throws<KeyNotFoundException>(() => RouteStop.Port("ZZZZZ"));
}
