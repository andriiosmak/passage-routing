using RouteStop = Passage.Routing.Contracts.RouteStop;
using Passage.Routing.Geography;
using GeoPoint = Passage.Routing.Contracts.GeoPoint;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using Passage.Routing.Coastal;
using Passage.Routing.Exceptions;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Exercises exact attachments, convenience-mask isolation and cache policy using deterministic local geography.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class CoordinateRoutingTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Panama_City_inside_bay_fix_leaves_the_channel_before_the_outer_entrance()
    {
        var router = MaritimeRouteService.CreateIndexedDefault();
        var port = RouteStop.Port("USPFN");
        var gps = RouteStop.Coordinate(30.1205, -85.73149902538569);
        var leg = Assert.Single(router.CalculateRoute([port, gps]).Legs);
        Assert.False(leg.ValidationUncertain);
        Assert.Equal(gps.Position, leg.WaterPoints[^1]);
        Assert.InRange(leg.DistanceNauticalMiles, 3.9, 8);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("US8BY", 40.6465, -74.063)]
    [InlineData("USACI", 44.662, -67.3622646)]
    [InlineData("USBFO", 34.699, -76.672)]
    [InlineData("USBWS", 48.969, -122.804)]
    [InlineData("USGIJ", 29.148, -89.916)]
    [InlineData("USOTH", 43.3655472, -124.3373411)]
    [InlineData("USACI", 44.652, -67.34829401241748)]
    [InlineData("USCAS", 44.30425, -68.77393543591761)]
    [InlineData("USOTH", 43.3846034, -124.2184853)]
    [InlineData("USYAK", 59.4230875, -140.1286625)]
    public void Mixed_harbour_routes_check_every_segment_and_keep_the_original_coordinate(string code, double lat, double lon)
    {
        var router = MaritimeRouteService.CreateIndexedDefault();
        var port = RouteStop.Port(code);
        var gps = RouteStop.Coordinate(lat, lon);
        foreach (var reverse in new[] { false, true })
        {
            RouteStop[] stops = reverse ? [gps, port] : [port, gps];
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var leg = Assert.Single(router.CalculateRoute(stops, deadline.Token).Legs);
            Assert.False(leg.ValidationUncertain);
            Assert.Equal(stops[0].Position, leg.WaterPoints[0]);
            Assert.Equal(stops[1].Position, leg.WaterPoints[^1]);
            Assert.All(leg.WaterPoints.Zip(leg.WaterPoints.Skip(1)), edge =>
                Assert.True(StrictGeography.Shared.CanTravel(edge.First, edge.Second)));
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Ushuaia_exact_routes_follow_the_channel(bool gpsStart, bool gpsEnd)
    {
        var a = new GeoPoint(-54.8171661, -68.2987037);
        var b = new GeoPoint(-54.765, -64.916);
        var router = MaritimeRouteService.CreateIndexedDefault();
        var route = await router.GetRouteAsync([a with { IsCoordinateEndpoint = gpsStart }, b with { IsCoordinateEndpoint = gpsEnd }], default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(a, water[0]);
        Assert.Equal(b, water[^1]);
        Assert.False(route.ValidationUncertain);
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(StrictGeography.Shared.CanTravel(edge.First, edge.Second)));
    }
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(-54.8171661, -68.2987037, -53.783333, -67.683333)]
    [InlineData(22.286364, 114.18831, 22.716667, 114.516667)]
    public async Task Mixed_route_keeps_the_pin_separate_from_the_checked_approach(double lat, double lon, double portLat, double portLon)
    {
        var gps = new GeoPoint(lat, lon) { IsCoordinateEndpoint = true };
        var port = new GeoPoint(portLat, portLon);
        var router = MaritimeRouteService.CreateIndexedDefault();
        foreach (var reverse in new[] { false, true })
        {
            var result = await router.GetRouteAsync(reverse ? [port, gps] : [gps, port], default);
            var water = WaterRouteGeometry.Points(result.Points);
            Assert.False(result.ValidationUncertain);
            Assert.Equal(gps with { IsCoordinateEndpoint = false }, reverse ? water[^1] : water[0]);
            Assert.Equal(port with { IsPortReference = true }, reverse ? result.Points[0] : result.Points[^1]);
            Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(StrictGeography.Shared.CanTravel(edge.First, edge.Second)));
        }
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task Rio_Grande_exact_position_inside_minimum_clearance_cannot_be_moved_offshore()
    {
        var pin = new GeoPoint(-53.783333, -67.683333);
        var router = MaritimeRouteService.CreateIndexedDefault();
        Assert.Equal(GeographicPlacement.Water, StrictGeography.Shared.ClassifyExact(pin));
        Assert.False(StrictGeography.Shared.CanTravel(pin, pin));
        var error = await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(
            () => router.GetRouteAsync([pin with { IsCoordinateEndpoint = true }, new(-54.765, -64.916)], default)
        );
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, error.Reason);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Malacca_exact_stops_do_not_backtrack_to_distant_network_vertices(bool reverse)
    {
        var router = MaritimeRouteService.CreateIndexedDefault();
        var stops = new[] { RouteStop.Coordinate(5, 98), RouteStop.Coordinate(1.35, 103.4) };
        if (reverse) Array.Reverse(stops);

        var leg = Assert.Single(router.CalculateRoute(stops).Legs);

        Assert.Equal(stops[0].Position, leg.WaterPoints[0]);
        Assert.Equal(stops[1].Position, leg.WaterPoints[^1]);
        Assert.False(leg.ValidationUncertain);
        Assert.InRange(leg.DistanceNauticalMiles, 390, 470);
        Assert.All(leg.WaterPoints, point => Assert.InRange(point.Latitude, 1.2, 5.2));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Offshore_shortcut_can_reach_an_exact_stop_just_inside_preferred_clearance()
    {
        var a = new GeoPoint(-34, 151.5);
        var b = new GeoPoint(-33.7306114504384, 151.70409134269462);
        var c = new GeoPoint(-33.65, 151.55);
        var network = MaritimeNetworkLoader.LoadDefault();
        Assert.False(network.PassageWaypoints.Contains(b));
        Assert.False(Passage.Routing.Approaches.PortApproachCatalog.IsApproachWaypoint(b));
        Assert.False(StrictGeography.Shared.HasOffshoreClearance(a, c, default));
        Assert.True(StrictGeography.Shared.CanTravel(a, c));
        Assert.True(network.Coastline!.CanTravel(a, c));
        var shortened = CoastalApproachShortener.ShortenStrict([a, b, c], network.Coastline!, new HashSet<GeoPoint>(), default);
        Assert.Equal(2, shortened.Count);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sydney_and_northern_offshore_coordinate_avoid_the_southern_network_excursion(bool reverse)
    {
        var sydney = new GeoPoint(-33.866667, 151.2);
        var offshore = new GeoPoint(-33.65, 151.55) { IsCoordinateEndpoint = true };
        GeoPoint[] stops = reverse ? [offshore, sydney] : [sydney, offshore];
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(new GeoPoint(-33.854167, 151.2), reverse ? water[^1] : water[0]);
        Assert.Equal(offshore with { IsCoordinateEndpoint = false }, reverse ? water[0] : water[^1]);
        Assert.InRange(route.DistanceNauticalMiles!.Value, 20, 30);
        Assert.All(water, point => Assert.True(point.Latitude > -33.9));
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(StrictGeography.Shared.CanTravel(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Upper_Waitemata_coordinate_and_Sydney_preserve_the_exact_water_endpoints(bool reverse)
    {
        var gps = new GeoPoint(-36.7927678, 174.6776083) { IsCoordinateEndpoint = true };
        var sydney = new GeoPoint(-33.866667, 151.2);
        GeoPoint[] stops = reverse ? [sydney, gps] : [gps, sydney];
        var router = MaritimeRouteService.CreateDefault();
        Assert.Equal(GeographicPlacement.Water, StrictGeography.Shared.ClassifyExact(sydney));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await router.GetRouteAsync(stops, deadline.Token);
        var water = WaterRouteGeometry.Points(result.Points);
        Assert.Equal(new GeoPoint(-33.854167, 151.2), !reverse ? water[^1] : water[0]);
        Assert.Equal(gps with { IsCoordinateEndpoint = false }, !reverse ? water[0] : water[^1]);
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(StrictGeography.Shared.CanTravel(edge.First, edge.Second)));
        Assert.InRange(result.DistanceNauticalMiles!.Value, 1200, 1700);
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;
        for (var i = 1; i < water.Count - 1; i++)
        {
            var incoming = GeographicDistance.Kilometers(water[i - 1], water[i]);
            var outgoing = GeographicDistance.Kilometers(water[i], water[i + 1]);
            var chord = GeographicDistance.Kilometers(water[i - 1], water[i + 1]);
            var sydneyEntrance = water[i].Latitude is > -33.85 and < -33.81 && water[i].Longitude is > 151.26 and < 151.31;
            Assert.False(
                chord * chord < incoming * incoming + outgoing * outgoing && incoming + outgoing - chord > (sydneyEntrance ? 0.5 : 3),
                $"Unnecessary course reversal at {water[i]} ({incoming + outgoing - chord:F2} km)."
            );
            Assert.False(
                chord * chord < incoming * incoming + outgoing * outgoing && incoming + outgoing - chord > 3 &&
                coastline.CanUseExtendedShortcut(water[i - 1], water[i + 1]) && StrictGeography.Shared.CanTravel(water[i - 1], water[i + 1])
            );
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cairns_to_the_exact_reef_coordinate_avoids_the_offshore_hook(bool reverse)
    {
        var cairns = new GeoPoint(-16.916667, 145.783333);
        var reef = new GeoPoint(-16.5846995, 145.9749445) { IsCoordinateEndpoint = true };
        GeoPoint[] stops = reverse ? [reef, cairns] : [cairns, reef];
        var router = MaritimeRouteService.CreateDefault();
        var result = await router.GetRouteAsync(stops, default);
        var water = WaterRouteGeometry.Points(result.Points);
        Assert.Equal(cairns, reverse ? water[^1] : water[0]);
        Assert.Equal(reef with { IsCoordinateEndpoint = false }, reverse ? water[0] : water[^1]);
        Assert.InRange(result.DistanceNauticalMiles!.Value, 20, 27.5);
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(StrictGeography.Shared.CanTravel(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Coromandel_to_Auckland_screenshot_coordinates_return_a_strictly_checked_route()
    {
        var coromandel = new GeoPoint(-36.7701049, 175.487709) { IsCoordinateEndpoint = true };
        var auckland = new GeoPoint(-36.7923941, 174.6779292) { IsCoordinateEndpoint = true };
        var route = await new MaritimeRouteService(MaritimeNetworkLoader.LoadDefault()).GetRouteAsync([coromandel, auckland], default);

        Assert.Equal(coromandel with { IsCoordinateEndpoint = false }, route.Points[0]);
        Assert.Equal(auckland with { IsCoordinateEndpoint = false }, route.Points[^1]);
        Assert.DoesNotContain(route.Points, point => point.IsPortReference);
        Assert.True(route.DistanceNauticalMiles > 0);
        Assert.All(route.Points.Zip(route.Points.Skip(1)), pair => Assert.True(StrictGeography.Shared.CanTravel(pair.First, pair.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Auckland_Coromandel_nearshore_coordinate_pair_returns_a_strictly_checked_route()
    {
        var auckland = new GeoPoint(-36.7918431, 174.6774158) { IsCoordinateEndpoint = true };
        var coromandel = new GeoPoint(-36.7685923, 175.4049683) { IsCoordinateEndpoint = true };
        var route = await new MaritimeRouteService(MaritimeNetworkLoader.LoadDefault()).GetRouteAsync([auckland, coromandel], default);

        Assert.Equal(auckland with { IsCoordinateEndpoint = false }, route.Points[0]);
        Assert.Equal(coromandel with { IsCoordinateEndpoint = false }, route.Points[^1]);
        Assert.DoesNotContain(route.Points, point => point.IsPortReference);
        Assert.True(route.DistanceNauticalMiles > 0);
        Assert.All(route.Points.Zip(route.Points.Skip(1)), pair => Assert.True(StrictGeography.Shared.CanTravel(pair.First, pair.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Southampton_to_North_Atlantic_coordinate_reaches_the_upper_harbour_in_both_directions(bool inbound)
    {
        var southampton = new GeoPoint(50.9, -1.4);
        var atlantic = new GeoPoint(41.7325, -49.9469) { IsCoordinateEndpoint = true };
        GeoPoint[] stops = inbound ? [atlantic, southampton] : [southampton, atlantic];
        var route = await new MaritimeRouteService(MaritimeNetworkLoader.LoadDefault()).GetRouteAsync(stops, default);
        var departure = inbound ? route.Points.Reverse().ToArray() : route.Points.ToArray();

        Assert.Equal(southampton.Latitude, departure[0].Latitude);
        Assert.Equal(southampton.Longitude, departure[0].Longitude);
        Assert.True(departure[0].IsPortReference);
        Assert.InRange(departure[1].Latitude, 50.88, 50.90);
        Assert.InRange(departure[1].Longitude, -1.43, -1.38);
        Assert.Contains(departure, p => p.Latitude is > 50.82 and < 50.88 && p.Longitude is > -1.43 and < -1.30);
        Assert.Equal(GeographicDistance.NauticalMiles(departure.Skip(1).ToArray()), route.DistanceNauticalMiles!.Value, 6);
        Assert.Equal(atlantic with { IsCoordinateEndpoint = false }, departure[^1]);
        Assert.True(route.DistanceNauticalMiles > 0);
        Assert.All(
            route.Points.Zip(route.Points.Skip(1)),
            pair =>
            {
                if (!pair.First.IsPortReference && !pair.Second.IsPortReference)
                {
                    Assert.True(StrictGeography.Shared.CanTravel(pair.First, pair.Second));
                }
            }
        );
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(41.7325, -49.9469)]
    [InlineData(51.5925, -8.52575)]
    public async Task Cobh_and_an_offshore_coordinate_reach_the_cruise_quay_in_both_directions(double latitude, double longitude)
    {
        var cobh = new GeoPoint(51.85, -8.3);
        var offshore = new GeoPoint(latitude, longitude) { IsCoordinateEndpoint = true };
        var berth = new GeoPoint(51.8477, -8.2998);
        var router = MaritimeRouteService.CreateDefault();
        using var outwardDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var outward = await router.GetRouteAsync([cobh, offshore], outwardDeadline.Token);
        using var inwardDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var inward = await router.GetRouteAsync([offshore, cobh], inwardDeadline.Token);

        Assert.Equal(cobh with { IsPortReference = true }, outward.Points[0]);
        Assert.Equal(outward.Points, inward.Points.Reverse());
        var water = WaterRouteGeometry.Points(outward.Points);
        Assert.Equal(offshore with { IsCoordinateEndpoint = false }, water[^1]);
        Assert.InRange(GeographicDistance.Kilometers(berth, water[0]), 0, 0.2);
        Assert.All(water.Zip(water.Skip(1)), pair => Assert.True(StrictGeography.Shared.CanTravel(pair.First, pair.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Open_atlantic_coordinate_pair_produces_a_strictly_checked_route(bool reverse)
    {
        var a = new GeoPoint(27.3717673, -41.8359375) { IsCoordinateEndpoint = true };
        var b = new GeoPoint(-20.6327843, -10.1953125) { IsCoordinateEndpoint = true };
        var start = reverse ? b : a;
        var end = reverse ? a : b;
        Assert.Equal(GeographicPlacement.Water, StrictGeography.Shared.Classify(start));
        Assert.Equal(GeographicPlacement.Water, StrictGeography.Shared.Classify(end));
        Assert.True(StrictGeography.Shared.CanTravel(start, end));

        var route = await new MaritimeRouteService(MaritimeNetworkLoader.LoadDefault()).GetRouteAsync([start, end], default);

        Assert.Equal(start.Latitude, route.Points[0].Latitude);
        Assert.Equal(start.Longitude, route.Points[0].Longitude);
        Assert.Equal(end.Latitude, route.Points[^1].Latitude);
        Assert.Equal(end.Longitude, route.Points[^1].Longitude);
        Assert.DoesNotContain(route.Points, point => point.IsPortReference);
        Assert.True(route.DistanceNauticalMiles > 0);
        for (var index = 1; index < route.Points.Count; index++)
        {
            Assert.True(StrictGeography.Shared.CanTravel(route.Points[index - 1], route.Points[index]));
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(-18.8127179, 155.9179688, false)]
    [InlineData(-18.8127179, 155.9179688, true)]
    [InlineData(-18.3128108, 158.90625, false)]
    [InlineData(-18.3128108, 158.90625, true)]
    public async Task Offshore_coordinates_and_Auckland_connect_through_strictly_checked_water(double latitude, double longitude, bool reverse)
    {
        var ocean = new GeoPoint(latitude, longitude) { IsCoordinateEndpoint = true };
        var auckland = new GeoPoint(-36.83851, 174.77164);
        GeoPoint[] stops = reverse ? [auckland, ocean] : [ocean, auckland];
        var router = new MaritimeRouteService(MaritimeNetworkLoader.LoadDefault());
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var route = await router.GetRouteAsync(stops, deadline.Token);
        var points = reverse ? route.Points.Reverse().ToArray() : route.Points.ToArray();

        Assert.Equal(ocean with { IsCoordinateEndpoint = false }, points[0]);
        Assert.Equal(auckland, points[^1]);
        Assert.DoesNotContain(points, point => point.IsPortReference);
        Assert.True(route.DistanceNauticalMiles > 0);
        for (var index = 1; index < points.Length; index++)
        {
            Assert.True(StrictGeography.Shared.CanTravel(points[index - 1], points[index]));
        }
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task Rejected_network_candidate_cannot_fall_back_to_a_land_crossing()
    {
        var a = new GeoPoint(-30, -100) { IsCoordinateEndpoint = true };
        var b = new GeoPoint(-30, -20) { IsCoordinateEndpoint = true };
        Assert.Equal(GeographicPlacement.Water, StrictGeography.Shared.Classify(a));
        Assert.Equal(GeographicPlacement.Water, StrictGeography.Shared.Classify(b));
        Assert.False(StrictGeography.Shared.CanTravel(a, b));
        // This deliberately permissive routing mask reproduces disagreement with the strict model.
        var network = MaritimeGraphBuilder.Build([new([a with { IsCoordinateEndpoint = false }, b with { IsCoordinateEndpoint = false }], null)], new Coastline([]));
        var failure = await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(() => new MaritimeRouteService(network).GetRouteAsync([a, b], default));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, failure.Reason);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Mixed_repair_omits_a_land_hint_and_keeps_the_exact_water_endpoints()
    {
        var a = new GeoPoint(-30, -140);
        var b = new GeoPoint(-30, -139) { IsCoordinateEndpoint = true };
        Assert.Equal(GeographicPlacement.Water, StrictGeography.Shared.Classify(a));
        var network = MaritimeGraphBuilder.Build([new([a, new(-25, 134), b with { IsCoordinateEndpoint = false }], null)], new Coastline([]));
        Assert.True(StrictGeography.Shared.CanTravel(a, b));
        var route = await new MaritimeRouteService(network).GetRouteAsync([a, b], default);
        Assert.Equal(new[] { a, b with { IsCoordinateEndpoint = false } }, route.Points);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Nearby_coordinate_attachments_retain_both_exact_water_endpoints()
    {
        var network = MaritimeGraphBuilder.Build([new([new(-30, -140), new(-30, -139)], null)], new Coastline([]));
        var a = new GeoPoint(-30, -139.999) { IsCoordinateEndpoint = true };
        var b = new GeoPoint(-30, -139.998) { IsCoordinateEndpoint = true };
        var route = await new MaritimeRouteService(network).GetRouteAsync([a, b], default);
        Assert.Equal(a.Latitude, route.Points[0].Latitude);
        Assert.Equal(a.Longitude, route.Points[0].Longitude);
        Assert.Equal(b.Longitude, route.Points[^1].Longitude);
        Assert.DoesNotContain(route.Points, p => p.IsPortReference);
        Assert.True(route.DistanceNauticalMiles > 0);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Coordinate_route_crosses_antimeridian_without_crossing_the_world()
    {
        var network = MaritimeGraphBuilder.Build([new([new(-30, 179), new(-30, -179)], null)], new Coastline([]));
        var route = await new MaritimeRouteService(network).GetRouteAsync(
            [new(-30, 179) { IsCoordinateEndpoint = true }, new(-30, -179) { IsCoordinateEndpoint = true }],
            default
        );
        Assert.Equal(179, route.Points[0].Longitude);
        Assert.Equal(181, route.Points[^1].Longitude);
        Assert.InRange(route.DistanceNauticalMiles!.Value, 90, 110);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Coordinate_endpoints_bypass_disagreeing_convenience_masks_only_with_strict_water_evidence()
    {
        var land = new WKTReader().Read("POLYGON ((-140.01 -30.01, -139.99 -30.01, -139.99 -29.99, -140.01 -29.99, -140.01 -30.01))");
        var network = MaritimeGraphBuilder.Build([new([new(-30, -140), new(-30, -139)], null)], new Coastline([land]));
        var a = new GeoPoint(-30, -140) { IsCoordinateEndpoint = true };
        var b = new GeoPoint(-30, -139) { IsCoordinateEndpoint = true };
        var route = await new MaritimeRouteService(network).GetRouteAsync([a, b], default);
        Assert.Equal(2, route.Points.Count);
        Assert.DoesNotContain(route.Points, point => point.IsPortReference);
        Assert.Equal(a.Latitude, route.Points[0].Latitude);
        Assert.Equal(a.Longitude, route.Points[0].Longitude);
        Assert.True(StrictGeography.Shared.CanTravel(route.Points[0], route.Points[^1]));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Canal_convenience_cannot_turn_raw_land_into_strict_water()
    {
        var polygon = new WKTReader().Read("POLYGON ((0 0, 2 0, 2 2, 0 2, 0 0))");
        var corridor = new GeometryFactory().CreateLineString([new(0, 1), new(2, 1)]).Buffer(0.005);
        var routing = new Coastline([polygon.Difference(corridor)]);
        Assert.True(routing.IsWater(new(1, 1)));
        Assert.Equal(GeographicPlacement.Land, new StrictGeography([polygon]).Classify(new(1, 1)));
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task Disconnected_network_is_no_path_not_a_timeout_or_fake_line()
    {
        var network = MaritimeGraphBuilder.Build(
            [
            new([new(-30, -140), new(-30, -139)], null),
            new([new(-30, -138), new(-30, -137)], null)],
            new Coastline([])
        );
        var exception = await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(
            () => new MaritimeRouteService(network).GetRouteAsync(
                [new(-30, -140), new(-30, -137) { IsCoordinateEndpoint = true }],
                default
            )
        );
        Assert.Equal(MaritimeRouteFailure.NoPath, exception.Reason);
    }
}
