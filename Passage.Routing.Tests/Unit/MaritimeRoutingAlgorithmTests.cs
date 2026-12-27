using GeoPoint = Passage.Routing.Contracts.GeoPoint;
using System.Text;
using System.Text.Json;
using Passage.Routing.Algorithms;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Exercises routing edge cases on small networks without a database or external services.
[Xunit.Trait("Category", "Unit")]
public sealed class MaritimeRoutingAlgorithmTests
{
    [Xunit.Trait("Suite", "Unit")]
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Compaction_retains_the_shorter_parallel_corridor(bool reverseOrder, bool reverseRoute)
    {
        var start = new GeoPoint(0, 0);
        var end = new GeoPoint(0, 2);
        var longMidpoint = new GeoPoint(2, 1);
        var shortMidpoint = new GeoPoint(0, 1);
        NetworkLine[] lines =
        [
            new([start, longMidpoint, end], null),
            new([start, shortMidpoint, end], null),
            new([start, new(0, -1)], null),
            new([end, new(0, 3)], null)
        ];
        var network = MaritimeGraphBuilder.Build(reverseOrder ? lines.Reverse().ToArray() : lines);
        var expected = reverseRoute ? new[] { end, shortMidpoint, start } : new[] { start, shortMidpoint, end };

        Assert.Equal(expected, MaritimePathFinder.Find(network, expected[0], expected[^1], default));
        Assert.Equal(new[] { longMidpoint, expected[^1] }, MaritimePathFinder.Find(network, longMidpoint, expected[^1], default));
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public async Task Reconstructs_intermediate_points_in_both_directions_and_preserves_revisits()
    {
        var service = Create([new(0, 1), new(0, 2), new(0, 3), new(0, 4)]);
        var route = await service.GetRouteAsync([new(0, 1), new(0, 4), new(0, 2)], default);
        Assert.Equal(new double[] { 1, 2, 3, 4, 3, 2 }, route.Points.Select(p => p.Longitude));
        Assert.True(route.DistanceNauticalMiles > 0);
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public async Task Endpoints_inside_a_compacted_chain_are_supported()
    {
        var service = Create([new(0, 1), new(0, 2), new(0, 3), new(0, 4)]);
        var route = await service.GetRouteAsync([new(0, 2), new(0, 3)], default);
        Assert.Equal(new GeoPoint[] { new(0, 2), new(0, 3) }, route.Points);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task Crossing_lines_are_not_connected_without_a_shared_vertex()
    {
        var service = Create([new(0, -1), new(0, 1)], new GeoPoint[] { new(-1, 0), new(1, 0) });
        var error = await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(
            () => service.GetRouteAsync([new(0, -1), new(1, 0)], default)
        );
        Assert.Equal(MaritimeRouteFailure.NoPath, error.Reason);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Projected_positions_do_not_join_disconnected_crossing_edges()
    {
        using var stream = new MemoryStream(
            Encoding.UTF8.GetBytes("""{"type":"FeatureCollection","features":[{"geometry":{"type":"LineString","coordinates":[[-1,0],[1,0]]}},{"geometry":{"type":"LineString","coordinates":[[0,-1],[0,1]]}}]}""")
        );
        var network = MaritimeNetworkLoader.Load(stream);
        var origin = NetworkSnapper.SnapToSegment(new(0, -0.1), network, default);
        var destination = NetworkSnapper.SnapToSegment(new(0.1, 0), network, default);
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() => ProjectedRouteFinder.Find(network, origin, destination, default));
        Assert.Equal(MaritimeRouteFailure.NoPath, failure.Reason);
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public async Task Distinct_positions_on_the_same_edge_keep_their_nonzero_network_distance()
    {
        var service = Create([new(0, 1), new(0, 3)]);
        var route = await service.GetRouteAsync([new(0, 1), new(0, 1.01)], default);
        Assert.Equal(2, route.Points.Count);
        Assert.Equal(1, route.Points[0].Longitude, 8);
        Assert.Equal(1.01, route.Points[^1].Longitude, 8);
        Assert.Equal(GeographicDistance.Kilometers(new(0, 1), new(0, 1.01)) / 1.852, route.DistanceNauticalMiles!.Value, 8);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Theory]
    [InlineData(1, 1)]
    [InlineData(0.98, 0.99)]
    public async Task Truly_coincident_network_positions_do_not_become_fake_successes(double first, double second)
    {
        var service = Create([new(0, 1), new(0, 3)]);
        var error = await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(
            () => service.GetRouteAsync([new(0, first), new(0, second)], default)
        );
        Assert.Equal(MaritimeRouteFailure.SameNetworkVertex, error.Reason);
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public async Task Projected_routes_follow_the_existing_bend_instead_of_cutting_between_stops()
    {
        var service = Create([new(0, 0), new(0, 1), new(1, 1)]);
        var route = await service.GetRouteAsync([new(0, 0.9), new(0.1, 1)], default);
        Assert.Equal(3, route.Points.Count);
        Assert.Equal(new GeoPoint(0, 1), route.Points[1]);
        Assert.Equal(0.9, route.Points[0].Longitude, 8);
        Assert.Equal(0.1, route.Points[^1].Latitude, 8);
        Assert.True(route.DistanceNauticalMiles > GeographicDistance.Kilometers(new(0, 0.9), new(0.1, 1)) / 1.852);
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public async Task Projection_keeps_multistop_legs_joined_and_does_not_mutate_the_shared_graph()
    {
        var service = Create([new(0, 1), new(0, 2), new(0, 3), new(0, 4)]);
        var results = await Task.WhenAll(
            Enumerable.Range(0, 16).Select(_ => Task.Run(() => service.GetRouteAsync([new(0, 1.01), new(0, 1.02), new(0, 3.9)], default)))
        );
        foreach (var route in results)
        {
            Assert.Equal(5, route.Points.Count);
            Assert.Equal(1.01, route.Points[0].Longitude, 8);
            Assert.Equal(1.02, route.Points[1].Longitude, 8);
            Assert.Equal(3.9, route.Points[^1].Longitude, 8);
            Assert.Equal(GeographicDistance.NauticalMiles(route.Points), route.DistanceNauticalMiles);
        }
        var unchanged = await service.GetRouteAsync([new(0, 1), new(0, 4)], default);
        Assert.Equal(new double[] { 1, 2, 3, 4 }, unchanged.Points.Select(point => point.Longitude));
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Theory]
    [InlineData(double.NaN, 1)]
    [InlineData(1, double.PositiveInfinity)]
    [InlineData(91, 1)]
    [InlineData(1, -181)]
    public async Task Rejects_invalid_input_coordinates(double latitude, double longitude)
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => Create([new(0, 1), new(0, 2)])
                .GetRouteAsync([new(latitude, longitude), new(0, 2)], default)
        );
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task Rejects_insufficient_stops_and_honours_cancellation()
    {
        var service = Create([new(0, 1), new(0, 2)]);
        foreach (GeoPoint[] stops in new[] { Array.Empty<GeoPoint>(), new[] { new GeoPoint(51.9225, 4.4792) } })
        {
            var failure = await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(() => service.GetRouteAsync(stops, default));
            Assert.Equal(MaritimeRouteFailure.InsufficientStops, failure.Reason);
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.GetRouteAsync([], new CancellationToken(true))
        );
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public void Unwrap_uses_normalized_direction_for_half_world_ties_and_does_not_mutate_input()
    {
        GeoPoint[] input = [new(1, 179), new(2, -179), new(3, 1), new(4, -179)];
        var result = Antimeridian.Unwrap(input);
        Assert.Equal(new double[] { 179, 181, 361, 181 }, result.Select(p => p.Longitude));
        Assert.Equal(-179, input[1].Longitude);
        Assert.Equal(new double[] { 1, 2, 3, 4 }, result.Select(p => p.Latitude));
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public void Distance_uses_spherical_short_path_across_dateline()
    {
        Assert.InRange(GeographicDistance.Kilometers(new(0, 179), new(0, -179)), 222.38, 222.40);
        Assert.Equal(0, GeographicDistance.Kilometers(new(90, 0), new(90, 0)));
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public async Task Concurrent_queries_do_not_mutate_the_network()
    {
        var service = Create([new(0, 1), new(0, 2), new(0, 3), new(0, 4)]);
        var results = await Task.WhenAll(
            Enumerable.Range(0, 32).Select(_ => Task.Run(() => service.GetRouteAsync([new(0, 2), new(0, 3)], default)))
        );
        Assert.All(results, result => Assert.Equal(new GeoPoint[] { new(0, 2), new(0, 3) }, result.Points));
    }

    internal static MaritimeRouteService Create(GeoPoint[] first, params GeoPoint[][] additional)
    {
        var lines = new[] { first }.Concat(additional);
        var json = JsonSerializer.Serialize(
            new
            {
                type = "FeatureCollection",
                features = lines.Select(
                    line => new
                    {
                        type = "Feature",
                        properties = new { },
                        geometry = new
                        {
                            type = "LineString",
                            coordinates = line.Select(p => new[] { p.Longitude, p.Latitude })
                        }
                    }
                )
            }
        );
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return new MaritimeRouteService(MaritimeNetworkLoader.Load(stream));
    }
}
