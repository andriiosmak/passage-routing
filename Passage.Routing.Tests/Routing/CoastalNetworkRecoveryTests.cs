using NetTopologySuite.Geometries;
using Passage.Routing.Algorithms;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Exercises automatic coastal attachment selection through the public routing service.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class CoastalNetworkRecoveryTests
{
    private static readonly GeoPoint Port = new(0, -140);
    private static readonly GeoPoint Partner = new(0, -139.2);
    private static readonly GeoPoint ReachableGateway = new(0.2, -139.9);

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task A_disconnected_nearest_shipping_line_does_not_hide_a_reachable_connection()
    {
        var network = Network(new Coastline([Headland()]));
        var service = new MaritimeRouteService(network);
        var outbound = await service.GetRouteAsync([Port, Partner], default);
        var inbound = await service.GetRouteAsync([Partner, Port], default);

        Assert.Equal(Port, outbound.Points[0]);
        Assert.Equal(Partner, outbound.Points[^1]);
        Assert.Equal(outbound.Points, inbound.Points.Reverse());
        Assert.Contains(outbound.Points, point => point.Latitude >= 0.15);
        Assert.All(outbound.Points.Zip(outbound.Points.Skip(1)), edge => Assert.True(network.Coastline!.CanTravel(edge.First, edge.Second)));
        Assert.InRange(outbound.DistanceNauticalMiles!.Value, 48, 80);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Dense_vertices_on_an_isolated_connection_do_not_hide_other_network_components()
    {
        var coastline = new Coastline([Headland()]);
        var isolated = Enumerable.Range(0, 16).Select(i => new GeoPoint(-0.025 + i * 0.003, -140.03)).ToArray();
        var distantPartner = new GeoPoint(0.2, -138.3);
        var network = MaritimeGraphBuilder.Build(
            [new NetworkLine(isolated, null), new NetworkLine([ReachableGateway, new(0.2, -139.5), distantPartner], null)],
            coastline
        );
        var service = new MaritimeRouteService(network);
        var result = await service.GetRouteAsync([Port, distantPartner], default);
        Assert.Equal(Port, result.Points[0]);
        Assert.Equal(distantPartner, result.Points[^1]);
        Assert.All(result.Points.Zip(result.Points.Skip(1)), edge => Assert.True(coastline.CanUseExtendedShortcut(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task A_missing_local_network_link_can_be_built_around_a_headland()
    {
        var coastline = new Coastline([Headland()]);
        var start = new GeoPoint(0, -140.85);
        var end = new GeoPoint(0, -138.95);
        var network = MaritimeGraphBuilder.Build(
            [
                new NetworkLine([start, new(0, -140.3)], null),
                new NetworkLine([new(0, -139.5), end], null)
            ],
            coastline
        );
        var service = new MaritimeRouteService(network);
        var result = await service.GetRouteAsync([start, end], default);
        var reverse = await service.GetRouteAsync([end, start], default);
        Assert.Equal(start, result.Points[0]);
        Assert.Equal(end, result.Points[^1]);
        Assert.Equal(result.Points, reverse.Points.Reverse());
        Assert.Contains(result.Points, point => point.Latitude >= 0.14);
        Assert.All(result.Points.Zip(result.Points.Skip(1)), edge => Assert.True(coastline.CanUseExtendedShortcut(edge.First, edge.Second)));
        Assert.InRange(result.DistanceNauticalMiles!.Value, 114, 150);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task An_alternate_attachment_requires_independent_geography_coverage()
    {
        var network = Network(new Coastline([Headland()], shortcutValidationRegions: []));
        var service = new MaritimeRouteService(network);
        var exception = await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(() => service.GetRouteAsync([Port, Partner], default));
        Assert.Equal(MaritimeRouteFailure.NoPath, exception.Reason);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task Independent_land_missing_from_the_runtime_mask_blocks_a_candidate()
    {
        var wall = new GeometryFactory().CreatePolygon(
            [new(-139.8, -1), new(-139.7, -1), new(-139.7, 1), new(-139.8, 1), new(-139.8, -1)]
        );
        var coastline = new Coastline([], shortcutValidationRegions: [(new Envelope(-141, -139, -1, 1), wall)]);
        var service = new MaritimeRouteService(Network(coastline));
        await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(() => service.GetRouteAsync([Port, Partner], default));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void A_long_water_detour_can_be_replaced_using_a_checked_network_attachment()
    {
        var coastline = new Coastline([Headland()]);
        var network = Network(coastline);
        GeoPoint[] baseline = [Port, new(-0.7, -140), new(-0.7, -139.2), Partner];
        Assert.All(baseline.Zip(baseline.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));

        var recovered = new CoastalNetworkRecovery(network, coastline).TryFind(new(Port, false), new(Partner, false), baseline, default);

        Assert.NotNull(recovered);
        Assert.Equal(Port, recovered[0]);
        Assert.Equal(Partner, recovered[^1]);
        Assert.InRange(GeographicDistance.NauticalMiles(recovered), 48, 80);
        Assert.All(recovered.Zip(recovered.Skip(1)), edge => Assert.True(coastline.CanUseExtendedShortcut(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void An_avoidable_reversal_can_be_removed_even_without_a_large_overall_detour()
    {
        var coastline = new Coastline([Headland()]);
        var network = Network(coastline);
        GeoPoint[] baseline = [Port, new(0.2, -140), new(0.2, -140.04), ReachableGateway, new(0.2, -139.5), Partner];
        Assert.All(baseline.Zip(baseline.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
        Assert.True(GeographicDistance.NauticalMiles(baseline) < GeographicDistance.Kilometers(Port, Partner) / 1.852 * 1.5);

        var recovered = new CoastalNetworkRecovery(network, coastline).TryFind(new(Port, false), new(Partner, false), baseline, default);

        Assert.NotNull(recovered);
        Assert.DoesNotContain(new GeoPoint(0.2, -140.04), recovered);
        Assert.True(GeographicDistance.NauticalMiles(recovered) < GeographicDistance.NauticalMiles(baseline));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void A_mixed_coordinate_and_port_keep_their_exact_positions_after_recovery()
    {
        var service = new MaritimeRouteService(Network(new Coastline([Headland()])));
        var result = service.CalculateRoute([RouteStop.Coordinate(Port.Latitude, Port.Longitude), RouteStop.Port(Partner.Latitude, Partner.Longitude)]);
        var water = Assert.Single(result.Legs).WaterPoints;
        Assert.Equal(Port, water[0]);
        Assert.Equal(Partner, water[^1]);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task A_port_in_isolated_water_remains_unavailable()
    {
        var factory = new GeometryFactory();
        var wall = factory.CreatePolygon(
            factory.CreateLinearRing([new(-140.03, -0.03), new(-139.97, -0.03), new(-139.97, 0.03), new(-140.03, 0.03), new(-140.03, -0.03)]),
            [factory.CreateLinearRing([new(-140.01, -0.01), new(-140.01, 0.01), new(-139.99, 0.01), new(-139.99, -0.01), new(-140.01, -0.01)])]
        );
        var network = Network(new Coastline([Headland(), wall]));
        var service = new MaritimeRouteService(network);
        await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(() => service.GetRouteAsync([Port, Partner], default));
    }

    private static MaritimeNetwork Network(Coastline coastline)
    {
        return MaritimeGraphBuilder.Build(
            [
                new NetworkLine([new(0, -139.96), new(-0.1, -139.96)], null),
                new NetworkLine([ReachableGateway, new(0.2, -139.5), Partner], null)
            ],
            coastline
        );
    }

    private static Polygon Headland()
    {
        return new GeometryFactory().CreatePolygon(
            [new(-139.98, -0.3), new(-139.92, -0.3), new(-139.92, 0.14), new(-139.98, 0.14), new(-139.98, -0.3)]
        );
    }
}
