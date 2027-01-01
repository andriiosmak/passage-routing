using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using System.Collections;
using Passage.Routing.Algorithms;
using Passage.Routing.Contracts;
using Passage.Routing.Coastal;
using Passage.Routing.Exceptions;
using Passage.Routing.Approaches;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

[Trait("Category", "Geography")]
[Trait("Suite", "Exceptions")]
public sealed class RepairFailureTests
{
    // Request timing begins after the service loads its shared map.
    public RepairFailureTests() => _ = StrictGeography.Shared;

    private static readonly GeoPoint A = new(-30, -140);
    private static readonly GeoPoint B = new(-30, -139);
    private static readonly CancellationToken Stopped = new(true);

    // A route can be cancelled while the engine is reading a stop or validating a leg.
    // Trigger the operation at a specified input access instead of racing a timer.
    private sealed class Stops<T>(IReadOnlyList<T> values, Action<int> read) : IReadOnlyList<T>
    {
        public T this[int index]
        {
            get
            {
                var value = values[index];
                read(index);
                return value;
            }
        }
        public int Count => values.Count;
        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void Exhausted_coarse_and_fine_grids_preserve_the_original_failure()
    {
        var error = new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
        var secondary = new MaritimeRouteUnavailableException(MaritimeRouteFailure.NoPath);
        var attempts = 0;
        var stops = new Stops<GeoPoint>([A, B], _ => throw (++attempts == 1 ? error : secondary));
        Assert.Same(error, Assert.Throws<MaritimeRouteUnavailableException>(() =>
            StrictCoordinateRouteRefiner.Refine(stops, default)));
        Assert.Equal(2, attempts);
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, error.Reason);
    }

    [Fact]
    public void A_secondary_budget_exhaustion_retains_the_strict_failure()
    {
        var failure = new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
        var attempts = 0;
        var stops = new Stops<GeoPoint>([A, B], _ =>
        {
            if (++attempts == 1) throw failure;
            throw new OperationCanceledException(Stopped);
        });
        Assert.Same(failure, Assert.Throws<MaritimeRouteUnavailableException>(() =>
            StrictCoordinateRouteRefiner.Refine(stops, default)));
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void Independent_repair_cancellation_is_translated_but_user_cancellation_retains_identity()
    {
        var exhausted = new Stops<GeoPoint>([A, B], _ => throw new OperationCanceledException(Stopped));
        var error = Assert.Throws<MaritimeRouteUnavailableException>(() => StrictCoordinateRouteRefiner.Refine(exhausted, default));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, error.Reason);
        using var caller = new CancellationTokenSource();
        var abandoned = new Stops<GeoPoint>([A, B], _ =>
        {
            caller.Cancel();
            caller.Token.ThrowIfCancellationRequested();
        });
        Assert.Equal(caller.Token, Assert.Throws<OperationCanceledException>(() =>
            StrictCoordinateRouteRefiner.Refine(abandoned, caller.Token)).CancellationToken);
        Assert.Equal(new[] { A, B }, StrictCoordinateRouteRefiner.Refine([A, B], default));
    }

    [Fact]
    public void Local_deadline_falls_back_to_the_checked_search_and_caller_cancellation_stops_it()
    {
        var count = 0;
        var gaps = new Stops<GeoPoint>([A, B], index =>
        {
            if (index == 0 && ++count == 1) throw new OperationCanceledException(Stopped);
        });
        Assert.Equal(new[] { A, B }, StrictCoordinateRouteRefiner.Refine(gaps, default));
        Assert.True(count >= 2);
        using var caller = new CancellationTokenSource();
        var late = new Stops<GeoPoint>([A, B], index =>
        {
            if (index == 0)
            {
                caller.Cancel();
                throw new OperationCanceledException(caller.Token);
            }
        });
        var error = Assert.Throws<OperationCanceledException>(() => StrictCoordinateRouteRefiner.Refine(late, caller.Token));
        Assert.True(error.CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public void A_land_based_strict_destination_cannot_survive_a_failed_local_repair()
    {
        GeoPoint land = new(51.51, -0.12);
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            StrictCoordinateRouteRefiner.Refine([A, land], default));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, failure.Reason);
        Assert.Equal(new[] { A, B }, StrictCoordinateRouteRefiner.Refine([A, B], default));
    }

    [Fact]
    public void Land_guards_distinguish_exact_geography_from_terminal_anchoring()
    {
        var blocked = new NetTopologySuite.Geometries.GeometryFactory().ToGeometry(
            new NetTopologySuite.Geometries.Envelope(-139.01, -138.99, -30.01, -29.99));
        var coastline = new Coastline([blocked]);
        var refiner = new CoastalRouteRefiner(coastline);
        foreach (var (start, end) in new[] { (A, B), (B, A) })
        {
            var failure = Assert.Throws<MaritimeRouteUnavailableException>(() =>
                refiner.Refine([], start, end, default, true, true));
            Assert.Equal(MaritimeRouteFailure.ValidationUncertain, failure.Reason);
        }
        Assert.Equal(new[] { A, B }, new CoastalRouteRefiner(new Coastline([])).Refine([], A, B, default, true, true));
        var london = new GeoPoint(51.51, -0.12);
        var error = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            new CoastalRouteRefiner(new Coastline([])).Refine([], A, london, default, true, false));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, error.Reason);
    }

    [Fact]
    public void A_cancelled_water_leg_cannot_be_mistaken_for_an_absent_approach()
    {
        var clean = new CoastalRouteRefiner(new Coastline([]));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() => clean.Refine([], A, B, Stopped)).CancellationToken);
        var reference = new GeoPoint(59.333333, 18.05);
        var guide = PortApproachCatalog.HarbourApproach(reference)!;
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            clean.Refine([], guide[0], B, Stopped)).CancellationToken);
        Assert.False(PortApproachCatalog.IsApproachWaypoint(A));
        Assert.Equal(new[] { A, B }, clean.Refine([], A, B, default));
    }

    [Fact]
    public void A_baseline_with_a_loop_is_not_accepted_when_the_graph_is_disconnected()
    {
        GeoPoint beyond = new(-30, -138);
        var network = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null), new NetworkLine([beyond, new(-30, -137)], null)]);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            new RouteCalculator(network).Calculate([new(A, false), new(B, false)], Stopped)).CancellationToken);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            OptionalChannel.FindBypass(network, [A, B], Stopped)).CancellationToken);
        Assert.Null(OptionalChannel.FindBypass(network, [A, B], default));
        var recovery = new CoastalNetworkRecovery(network, new Coastline([]));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            recovery.TryFind(new(A, false), new(B, false), [A, B, A, B], Stopped)).CancellationToken);
    }

    [Fact]
    public void Local_shortening_timeout_retains_the_validated_path_without_eating_caller_cancellation()
    {
        var coast = new Coastline([]);
        GeoPoint turn = new(-30.04, -139.5);
        var interrupted = new Stops<GeoPoint>([A, turn, B], index =>
        {
            if (index == 1) throw new OperationCanceledException(Stopped);
        });
        Assert.Same(interrupted, CoastalApproachShortener.ShortenStrict(interrupted, coast, new HashSet<GeoPoint>(), default));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            CoastalApproachShortener.Shorten([A, turn, B], coast, Stopped)).CancellationToken);
        var linked = Assert.Throws<OperationCanceledException>(() =>
            CoastalApproachShortener.ShortenStrict([A, turn, B], coast, new HashSet<GeoPoint>(), Stopped));
        Assert.True(linked.CancellationToken.IsCancellationRequested);
        var shortLeg = new GeoPoint(-30, -139.99);
        Assert.Equal(new[] { A, shortLeg }, CoastalApproachShortener.Shorten([A, new(-30.005, -139.995), shortLeg], coast, default));
    }

    [Fact]
    public void Optional_clearance_timeout_preserves_the_route_and_a_cancelled_request_propagates()
    {
        var refiner = new OpenSeaClearanceRefiner(new Coastline([]), new StrictGeography([]));
        var timed = new Stops<GeoPoint>([A, B], _ => throw new OperationCanceledException(Stopped));
        Assert.Same(timed, refiner.Refine(timed, new HashSet<GeoPoint>(), new HashSet<(GeoPoint, GeoPoint)>(), default));
        Assert.Throws<OperationCanceledException>(() =>
            refiner.Refine([A, B], new HashSet<GeoPoint>(), new HashSet<(GeoPoint, GeoPoint)>(), Stopped));
        Assert.Equal(new[] { A, B }, refiner.Refine([A, B], new HashSet<GeoPoint>(), new HashSet<(GeoPoint, GeoPoint)> { (A, B) }, default));
    }

    [Fact]
    public void No_global_time_left_keeps_the_source_but_the_request_token_still_wins_when_work_begins()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var refiner = new GlobalLandDetourRefiner(new GlobalLandReference(fixture.Path), new StrictGeography([]));
        GeoPoint[] leg = [A, B];
        HashSet<(GeoPoint, GeoPoint)> links = [];
        Assert.Same(leg, refiner.Refine(leg, [], links, default, availableTime: TimeSpan.Zero));
        Assert.Throws<OperationCanceledException>(() => refiner.Refine(leg, [], links, Stopped));
        var attempt = 0;
        var timed = new Stops<GeoPoint>(leg, _ =>
        {
            if (++attempt == 5) throw new OperationCanceledException(Stopped);
        });
        Assert.Equal(leg, refiner.Refine(timed, [], links, default));
        Assert.True(attempt >= 5);
        Assert.Equal(leg, refiner.Refine(leg, [], links, default));
    }

    [Fact]
    public void An_unexpected_interrupt_does_not_convert_a_failed_crossing_into_a_detour()
    {
        var source = new Stops<GeoPoint>([A, B], _ => throw new OperationCanceledException(Stopped));
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var index = new GlobalLandReference(fixture.Path);
        var token = Assert.Throws<OperationCanceledException>(() =>
            new GlobalLandDetourRefiner(index, new StrictGeography([])).Refine(
                source, [], new HashSet<(GeoPoint, GeoPoint)>(), default));
        Assert.Equal(Stopped, token.CancellationToken);
        Assert.True(index.IsClear(A, B, 0, default));
    }

    [Fact]
    public void Exact_coordinate_and_approximate_port_failures_are_kept_distinct()
    {
        var solid = new NetTopologySuite.Geometries.GeometryFactory().ToGeometry(
            new NetTopologySuite.Geometries.Envelope(-140.2, -139.8, -30.2, -29.8));
        var service = new CoastalRouteRefiner(new Coastline([solid]));
        // No verified guide and the nearest exit is over twenty kilometres from the pin.
        var distant = Assert.Throws<MaritimeRouteUnavailableException>(() => service.Refine([], A, B, default));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, distant.Reason);
        var nearby = A with { Longitude = -139.81 };
        var directoryRoute = service.Refine([], nearby, B, default);
        Assert.Equal(nearby with { IsPortReference = true }, directoryRoute[0]);
        Assert.False(directoryRoute[1].IsPortReference);
        Assert.NotEqual(nearby, directoryRoute[1]);
        Assert.InRange(Passage.Routing.Geography.GeographicDistance.Kilometers(nearby, directoryRoute[1]), 0, 5);
        var start = new GeoPoint(-30, -141);
        var error = Assert.Throws<MaritimeRouteUnavailableException>(() => service.Refine([], start, A, default, true, false));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, error.Reason);
        var abandoned = Assert.Throws<OperationCanceledException>(() => service.Refine([], start, A, Stopped, true, false));
        Assert.Equal(Stopped, abandoned.CancellationToken);
        var marker = new GeoPoint(59.333333, 18.05);
        var direct = new CoastalRouteRefiner(new Coastline([]));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            direct.Refine([], marker, B, Stopped, false, true)).CancellationToken);
        Assert.Equal(new[] { B, new GeoPoint(-30, -138) }, service.Refine([], B, new(-30, -138), default, true, true));
    }

    [Fact]
    public void A_cancelled_direct_calculation_cannot_publish_a_partial_attachment()
    {
        using var source = new CancellationTokenSource();
        var network = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)]);
        var router = new RouteCalculator(network);
        var stops = new Stops<ResolvedRouteStop>([new(A, false), new(B, false)], _ => source.Cancel());
        Assert.Equal(source.Token, Assert.Throws<OperationCanceledException>(() => router.Calculate(stops, source.Token)).CancellationToken);
        Assert.NotEmpty(router.Calculate([new(A, false), new(B, false)], default).Points);
    }

    [Fact]
    public void A_caller_cancelled_during_orientation_cannot_receive_a_retained_clearance_result()
    {
        var model = new StrictGeography([]);
        var coastline = new Coastline([]);
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var active = new GlobalLandReference(fixture.Path);
        var caller = new CancellationTokenSource();
        using (caller)
        {
            var stops = new Stops<GeoPoint>([A, B], index =>
            {
                if (index == 1) caller.Cancel();
            });
            Assert.Throws<OperationCanceledException>(() =>
                new OpenSeaClearanceRefiner(coastline, model).Refine(stops,
                    new HashSet<GeoPoint>(), new HashSet<(GeoPoint, GeoPoint)>(), caller.Token));
            Assert.True(caller.IsCancellationRequested);
            Assert.False(active.IsClear(new(84, 0), B, 0, default));
        }
        Assert.True(active.IsClear(A, B, 0, default));
    }

    [Fact]
    public void Returned_graph_points_cannot_replace_the_real_anchor_of_a_strict_stop()
    {
        var coast = new Coastline([]);
        var marker = new GeoPoint(-30.003, -140.001);
        var baseLine = new[] { A, marker, B };
        Assert.False(PortApproachCatalog.IsApproachWaypoint(marker));
        var routing = new CoastalRouteRefiner(coast);
        var points = routing.Refine(baseLine, A, B, default, true, true);
        Assert.Equal(A, points[0]);
        Assert.Equal(B, points[^1]);
        Assert.DoesNotContain(points, p => p.IsPortReference);
        Assert.Throws<OperationCanceledException>(() => routing.Refine(baseLine, A, B, Stopped, true, true));
        Assert.Equal(A, baseLine[0]);
    }

    [Fact]
    public void An_offset_channel_can_pass_the_floor_but_fail_the_bank_margin()
    {
        var factory = new NetTopologySuite.Geometries.GeometryFactory();
        var south = factory.ToGeometry(new NetTopologySuite.Geometries.Envelope(-1, 1, -1, -0.0005));
        var north = factory.ToGeometry(new NetTopologySuite.Geometries.Envelope(-1, 1, 0.003, 1));
        var water = new StrictGeography([south, north]);
        var start = new GeoPoint(0, 0);
        var end = new GeoPoint(0, 0.01);
        Assert.True(water.CanTravel(start, start));
        Assert.True(water.IsNarrowPassage(start, end, default));
        Assert.False(water.CanTravel(start, end));
        Assert.False(water.CanTravel(end, start));
        Assert.True(water.CanTravel(new(0.00125, 0), new(0.00125, 0.01)));
    }

    [Fact]
    public void Spatial_queries_observe_caller_cancellation_at_each_bank_and_buffer_poll()
    {
        var factory = new GeometryFactory();
        var bank = PreparedGeometryFactory.Prepare(factory.ToGeometry(new Envelope(-1, 1, 0.001, 1)));
        var start = new GeoPoint(0, 0);
        var end = new GeoPoint(0, 0.01);
        void Check(int target, bool supplyBank, Func<StrictGeography, CancellationToken, bool> travel)
        {
            using var caller = new CancellationTokenSource();
            var queries = 0;
            var water = new StrictGeography(envelope =>
            {
                if (++queries == target)
                {
                    caller.Cancel();
                    return supplyBank ? [bank] : Array.Empty<IPreparedGeometry>();
                }
                return envelope.Intersects(bank.Geometry.EnvelopeInternal) ? [bank] : Array.Empty<IPreparedGeometry>();
            });
            var error = Assert.Throws<OperationCanceledException>(() => travel(water, caller.Token));
            Assert.Equal(caller.Token, error.CancellationToken);
            Assert.Equal(target, queries);
            Assert.True(water.CanTravel(start, end));
        }
        Check(1, true, (g, t) => g.IsNarrowPassage(start, end, t));
        Check(1, true, (g, t) => g.HasOffshoreClearance(start, end, t));
        Check(2, true, (g, t) => g.HasOffshoreClearance(start, end, t));
        Check(1, false, (g, t) => g.CanTravel(start, end, t));
        Check(2, true, (g, t) => g.CanTravel(start, end, t));
    }

    [Fact]
    public void Polar_gaps_reject_straight_and_grid_detours_without_fabricating_water()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var refiner = new GlobalLandDetourRefiner(new GlobalLandReference(fixture.Path), new StrictGeography([]));
        var pole = new GeoPoint(84, 0);
        var other = new GeoPoint(84, 1);
        Assert.Null(refiner.TryStraightOffshorePath(pole, other, 12, 1, default));
        Assert.Null(refiner.FindDetour(pole, other, 1, default));
        Assert.Equal(new[] { A, B }, refiner.TryStraightOffshorePath(A, B, 96, 1, default));
        Assert.Equal(new[] { B, A }, refiner.FindDetour(B, A, 1, default));
        Assert.False(refiner.PreservesOffshoreTransition(A, A, B, B, 1, default));
    }

    [Fact]
    public void Corridor_and_transition_loops_preserve_the_cancelled_request_and_original_turn()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var refiner = new GlobalLandDetourRefiner(new GlobalLandReference(fixture.Path), new StrictGeography([]));
        var turn = new GeoPoint(-30.01, -139.5);
        List<GeoPoint> route = [A, turn, B];
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            refiner.SmoothTransitions(route, new HashSet<GeoPoint>(), Stopped)).CancellationToken);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            refiner.ExtendOffshoreCorridors(route, [], new HashSet<(GeoPoint, GeoPoint)>(), null, Stopped)).CancellationToken);
        Assert.Equal(new[] { A, turn, B }, route);
        refiner.SmoothTransitions(route, new HashSet<GeoPoint> { turn }, default);
        Assert.Equal(new[] { A, turn, B }, route);
    }

    [Fact]
    public void A_blocked_departure_exhausts_local_hints_and_translates_terminal_search_failure()
    {
        var land = new GeoPoint(51.51, -0.12);
        var hint = new GeoPoint(51.5, 1.05);
        var geography = StrictGeography.Shared;
        Assert.Equal(GeographicPlacement.Land, geography.ClassifyExact(land));
        Assert.Equal(GeographicPlacement.Water, geography.ClassifyExact(hint));
        Assert.False(geography.CanTravel(land, hint));
        var rejected = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            new CoastalPathFinder(geography).Find(land, hint, default));
        Assert.Equal(MaritimeRouteFailure.EndpointOnLand, rejected.Reason);
        var reads = 0;
        var input = new Stops<GeoPoint>([land, hint, B], i => { if (i == 1) reads++; });
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            StrictCoordinateRouteRefiner.Refine(input, default));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, failure.Reason);
        Assert.Equal(6, reads);
        Assert.Equal(new[] { A, B }, StrictCoordinateRouteRefiner.Refine([A, B], default));
    }

    [Fact]
    public void Cancelling_at_the_local_target_prevents_any_later_hint_read()
    {
        using var caller = new CancellationTokenSource();
        var input = new Stops<GeoPoint>([A, B with { IsPortReference = true }, A], i =>
        {
            if (i == 1) caller.Cancel();
        });
        var error = Assert.Throws<OperationCanceledException>(() =>
            StrictCoordinateRouteRefiner.Refine(input, caller.Token));
        Assert.True(caller.IsCancellationRequested);
        Assert.True(error.CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public void Offshore_scans_abort_before_selecting_a_partial_exit_or_leg()
    {
        var coast = new Coastline([], adaptiveClearanceRegions: [new Envelope(-150, -130, -40, -20)]);
        var refiner = new OpenSeaClearanceRefiner(coast, new StrictGeography([]));
        GeoPoint[] route = [A, new(-30.1, -139.5), B];
        void Cancelled(Action work) => Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(work).CancellationToken);
        Cancelled(() => refiner.ShortenPreferredClearance(route, Stopped));
        Cancelled(() => refiner.ImproveVerifiedIntervals(route, Stopped));
        Cancelled(() => refiner.ImproveOffshoreInterior(route, Stopped));
        Cancelled(() => refiner.FindOffshoreExits(A, Stopped));
        Cancelled(() => refiner.TryOffshoreLeg(A, B, 96, (_, _, _) => true, Stopped));
        Assert.Equal(new[] { A, B }, refiner.ShortenPreferredClearance(route, default));
        Assert.NotEmpty(refiner.FindOffshoreExits(A, default));
        Assert.NotNull(refiner.TryOffshoreLeg(A, B, 96, (_, _, _) => true, default));
    }

    [Fact]
    public void Polar_and_overlong_offshore_options_have_no_fabricated_connection()
    {
        var refiner = new OpenSeaClearanceRefiner(new Coastline([]), new StrictGeography([]));
        var north = new GeoPoint(85, 1);
        var east = new GeoPoint(85, 2);
        Assert.Null(refiner.TryOffshoreLeg(north, east, 10, (_, _, _) => true, default));
        Assert.Null(refiner.TryOffshoreConnection(north, east, 10, default));
        Assert.Null(refiner.TryOffshoreLeg(A, B, 1, (_, _, _) => true, default));
        Assert.NotNull(refiner.TryOffshoreLeg(A, B, 96, (_, _, _) => true, default));
    }

    [Fact]
    public void Optional_corridor_handles_unavailable_water_and_local_timeout_but_propagates_request_abort()
    {
        var samples = OpenSeaClearanceRefiner.SampleRoute([A, B]);
        var unmapped = new OpenSeaClearanceRefiner(new Coastline([], shortcutValidationRegions: []), new StrictGeography([]));
        Assert.Null(unmapped.TryOffshoreCorridor(samples, default));
        var probes = 0;
        var interrupted = new StrictGeography(_ =>
        {
            probes++;
            throw new OperationCanceledException(Stopped);
        });
        var refiner = new OpenSeaClearanceRefiner(new Coastline([]), interrupted);
        Assert.Null(refiner.TryOffshoreCorridor(samples, default));
        Assert.True(probes > 0);
        Assert.Throws<OperationCanceledException>(() => refiner.TryOffshoreCorridor(samples, Stopped));
        var open = new OpenSeaClearanceRefiner(new Coastline([]), new StrictGeography([]));
        var path = Assert.IsAssignableFrom<IReadOnlyList<GeoPoint>>(open.TryOffshoreCorridor(samples, default));
        Assert.Equal(A, path[0]);
        Assert.Equal(B, path[^1]);
    }

    [Fact]
    public void Interrupted_straightening_preserves_the_unchecked_tail_and_aborts_section_scans()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var detour = new GlobalLandDetourRefiner(new GlobalLandReference(fixture.Path), new StrictGeography([]));
        List<GeoPoint> points = [A, new(-30.2, -139.5), B];
        var links = new HashSet<(GeoPoint, GeoPoint)>();
        Assert.Equal(points, detour.StraightenOpenWater(points, points, [], links, null, Stopped));
        Assert.Equal(new[] { A, B }, detour.StraightenOpenWater(points, points, [], links, null, default));
        var repaired = 0;
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            detour.ExtendOffshoreCorridors(points, [], links, null, Stopped)).CancellationToken);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            detour.ImproveClearanceSections(points, [], links, null, Stopped, ref repaired, out _)).CancellationToken);
        Assert.Equal(0, repaired);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            detour.ImproveClearanceSection([A, B], Stopped)).CancellationToken);
        Assert.False(detour.IsConstrained(A, B, default));
        Assert.Null(detour.ImproveClearanceSection([A], default));
        Assert.Null(detour.ImproveClearanceSection([A, B], default));
    }

    [Fact]
    public void An_uncovered_section_cannot_use_a_missing_departure_or_arrival_exit()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var detour = new GlobalLandDetourRefiner(new GlobalLandReference(fixture.Path), new StrictGeography([]));
        var polar = new GeoPoint(84, -140);
        var neighbour = new GeoPoint(84, -139);
        Assert.Null(detour.TryOuterArc([A, polar], 18.52, default));
        Assert.Null(detour.TryOuterArc([polar, A], 18.52, default));
        Assert.Null(detour.TryWholeSectionDetour([polar, neighbour], default));
        Assert.Null(detour.TryWholeSectionDetour([A, polar], default));
        Assert.NotNull(detour.TryWholeSectionDetour([A, B], default));
    }

    [Fact]
    public void Incomplete_metadata_and_invalid_polygon_storage_fail_closed_on_private_indexes()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        Assert.Null(GlobalLandReference.CreateDefault(fixture.Path, "already-verified"));
        var unavailable = new GlobalLandReference(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
        Assert.Equal(GlobalLandReference.SegmentStatus.Unavailable,
            unavailable.InspectUncached(A, B, 0, default, true, false).Status);
        Assert.Equal(GlobalLandReference.SegmentStatus.CoveredClear,
            new GlobalLandReference(fixture.Path).InspectUncached(A, B, 0, default, true, false).Status);
    }

    [Fact]
    public void Cancellation_inside_a_polygon_stream_propagates_through_cached_and_uncached_queries()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([
            [[-139.9, -30.1], [-139.9, -29.9], [-139.8, -29.9], [-139.8, -30.1], [-139.9, -30.1]]
        ]);
        var index = new GlobalLandReference(fixture.Path);
        var end = new GeoPoint(-30, -139.7);
        var search = index.ForSearch();
        var reading = Assert.Throws<OperationCanceledException>(() =>
            index.InspectUncached(A, end, 0, Stopped, true, false));
        Assert.Equal(0, search.CachedPolygonCount);
        Assert.Equal(Stopped, reading.CancellationToken);
        Assert.Equal(GlobalLandReference.SegmentStatus.LandIntersection, search.InspectUncached(A, end, 0, default, true, false).Status);
        var cached = Assert.Throws<OperationCanceledException>(() =>
            search.InspectUncached(A, end, 0, Stopped, true, false));
        Assert.True(search.CachedPolygonCount > 0);
        Assert.Equal(Stopped, cached.CancellationToken);
        Assert.Equal(GlobalLandReference.SegmentStatus.LandIntersection, search.Check(A, end, 0));
    }

    [Fact]
    public void Missing_channels_and_distant_anchors_never_authorize_an_implicit_join()
    {
        var refiner = new CoastalRouteRefiner(new Coastline([]));
        Assert.Null(refiner.JoinRiver(A, B, [A], [B], default));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            refiner.JoinChannel(A, B, [A, B], true, Stopped)).CancellationToken);
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            CoastalRouteRefiner.ValidateStrictTerminal(A, B, null));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, failure.Reason);
        CoastalRouteRefiner.ValidateStrictTerminal(A, A, null);
    }

    [Fact]
    public void Snapping_an_expired_line_cannot_publish_a_phantom_vertex()
    {
        var vertices = new List<GeoPoint> { A, B };
        var points = new Stops<GeoPoint>(vertices, i =>
        {
            // The last indexed access scores the edge. The subsequent vertex scan
            // sees the backing list after the provider withdraws that edge.
            if (i == 1) vertices.Clear();
        });
        var line = new NetworkLine(points, null);
        var network = new MaritimeNetwork([], [line], [], new(), new(), new(), null);
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() => NetworkSnapper.Snap(A, network, default));
        Assert.Equal(MaritimeRouteFailure.CannotSnap, failure.Reason);
        Assert.Empty(vertices);
        Assert.Equal(A, NetworkSnapper.Snap(A, MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)]), default));
    }

    [Fact]
    public void Route_completion_requires_a_coastline_when_global_validation_is_mandatory()
    {
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)]);
        var calculator = new RouteCalculator(graph, requireGlobalIndex: true);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var error = Assert.Throws<InvalidOperationException>(() => calculator.Finalizer.Complete([A, B], 52, [A, B], started, default));
        Assert.Contains("unavailable", error.Message);
        Assert.Equal(new[] { A, B }, new RouteCalculator(graph).Finalizer.Complete([A, B], 52, [A, B], started, default).Points);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            calculator.CalculatePath([new(A, false), new(B, false)], started, Stopped, null, null)).CancellationToken);
    }

    [Fact]
    public void A_disconnected_leg_rethrows_no_path_when_recovery_has_no_valid_window()
    {
        var coast = new Coastline([], shortcutValidationRegions: []);
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null),
            new NetworkLine([new(-29, -138), new(-29, -137)], null)], coast);
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            new RouteCalculator(graph).Calculate([new(A, false), new(new(-29, -137), false)], default));
        Assert.Equal(MaritimeRouteFailure.NoPath, failure.Reason);
    }

    [Fact]
    public void A_mixed_route_cannot_hide_an_unchecked_land_leg_between_named_stops()
    {
        var city = new GeoPoint(51.51, -0.12);
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, city, B], null)]);
        var error = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            new RouteCalculator(graph).Calculate([new(A, true), new(city, false), new(B, false)], default));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, error.Reason);
        Assert.Equal(new[] { A, city, B }, new RouteCalculator(graph).Calculate(
            [new(A, false), new(city, false), new(B, false)], default).Points);
    }

    [Fact]
    public void Shadow_logging_observes_request_abort_without_raising_a_route_failure()
    {
        Assert.NotNull(GlobalLandReference.Shared);
        var links = new HashSet<(GeoPoint, GeoPoint)>();
        var stops = new Stops<GeoPoint>([A, B], _ => throw new InvalidOperationException("Unexpected lookup"));
        RouteFinalizer.LogGlobalClearanceShadow(stops, links, [], Stopped);
        RouteFinalizer.LogGlobalClearanceShadow([A, B], links, [], default);
    }

    [Fact]
    public void The_final_fallback_hint_loop_honours_cancellation_before_reading_a_destination()
    {
        using var caller = new CancellationTokenSource();
        var departures = 0;
        var input = new Stops<GeoPoint>([A, B], i =>
        {
            if (i != 0) return;
            if (++departures == 1) throw new OperationCanceledException(Stopped);
            caller.Cancel();
        });
        var error = Assert.Throws<OperationCanceledException>(() => StrictCoordinateRouteRefiner.Refine(input, caller.Token));
        Assert.Equal(2, departures);
        Assert.True(error.CancellationToken.IsCancellationRequested);
        Assert.True(caller.IsCancellationRequested);
    }

    [Fact]
    public void A_request_cancelled_during_an_uncertain_search_never_starts_the_finer_grid()
    {
        using var caller = new CancellationTokenSource();
        var reads = 0;
        var input = new Stops<GeoPoint>([A, B], _ =>
        {
            reads++;
            caller.Cancel();
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
        });
        var error = Assert.Throws<OperationCanceledException>(() => StrictCoordinateRouteRefiner.Refine(input, caller.Token));
        Assert.Equal(caller.Token, error.CancellationToken);
        Assert.Equal(1, reads);
    }

    [Fact]
    public void A_voyage_deadline_preserves_the_source_and_the_final_poll_preserves_caller_identity()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var index = new GlobalLandReference(fixture.Path);
        GeoPoint[] route = [A, B];
        var links = new HashSet<(GeoPoint, GeoPoint)>();
        var schedules = 0;
        var expired = new GlobalLandDetourRefiner(index, new StrictGeography([]), schedule: (source, _) =>
        {
            schedules++;
            source.Cancel();
        });
        Assert.Equal(route, expired.Refine(route, [], links, default));
        Assert.Equal(2, schedules);
        schedules = 0;
        using var caller = new CancellationTokenSource();
        var finishing = new GlobalLandDetourRefiner(index, new StrictGeography([]), schedule: (_, _) =>
        {
            if (++schedules == 2) caller.Cancel();
        });
        var error = Assert.Throws<OperationCanceledException>(() => finishing.Refine(route, [], links, caller.Token));
        Assert.Equal(2, schedules);
        Assert.Equal(caller.Token, error.CancellationToken);
    }

    [Fact]
    public void Optional_clearance_and_straightening_handle_independent_search_interrupts()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var index = new GlobalLandReference(fixture.Path);
        var links = new HashSet<(GeoPoint, GeoPoint)>();
        var reads = 0;
        var clearance = new StrictGeography(_ =>
        {
            if (++reads == 1) throw new OperationCanceledException(Stopped);
            return [];
        });
        var repair = new GlobalLandDetourRefiner(index, clearance);
        Assert.Equal(new[] { A, B }, repair.Refine([A, B], [], links, default));
        Assert.Equal(1, reads);
        var bend = new GeoPoint(-30, -139.5);
        var interrupted = new StrictGeography(_ => throw new OperationCanceledException(Stopped));
        var finishing = new GlobalLandDetourRefiner(index, interrupted);
        Assert.Equal(new[] { A, bend, B }, finishing.Refine([A, bend, B], [], links, default,
            availableTime: TimeSpan.FromMilliseconds(350)));
    }

    [Fact]
    public void Pair_ranking_cancellation_and_exhausted_exit_pairs_do_not_publish_a_partial_section()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        using var caller = new CancellationTokenSource();
        var repair = new GlobalLandDetourRefiner(new GlobalLandReference(fixture.Path), new StrictGeography([]),
            onStage: stage =>
            {
                if (stage == RepairStage.RankExits) caller.Cancel();
            });
        var route = new[] { A, B };
        var error = Assert.Throws<OperationCanceledException>(() => repair.TryWholeSectionDetour(route, caller.Token));
        Assert.Equal(caller.Token, error.CancellationToken);
        using var barrier = GlobalLandReferenceTests.TestIndex.Create([
            [[-139.51, -31], [-139.51, -29], [-139.49, -29], [-139.49, -31], [-139.51, -31]]
        ]);
        var bounded = new GlobalLandDetourRefiner(new GlobalLandReference(barrier.Path), new StrictGeography([]));
        Assert.Null(bounded.TryWholeSectionDetour([A, B], default));
        Assert.NotNull(repair.TryWholeSectionDetour([A, B], default));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Exhausted_optional_searches_retain_the_checked_coast_and_endpoints(bool timeLimit)
    {
        var factory = new GeometryFactory();
        var headland = factory.ToGeometry(new Envelope(-139.54, -139.46, -29.96, -29.9));
        var coast = new Coastline([], adaptiveClearanceRegions: [new Envelope(-150, -130, -40, -20)]);
        var geography = new StrictGeography([headland]);
        var rejected = new CoastalPathFinder((_, _, _) => false);
        var searches = 0;
        var refiner = new OpenSeaClearanceRefiner(coast, geography, (_, a, b, budget) =>
        {
            searches++;
            Assert.True(budget.CanBeCanceled);
            return rejected.Find(a, b, timeLimit ? Stopped : budget);
        });
        GeoPoint[] leg = [A, new(-30, -139.5), B];
        Assert.Equal(leg, refiner.ImproveVerifiedIntervals(leg, default));
        Assert.True(searches > 0);
        searches = 0;
        Assert.Equal(leg, refiner.ImproveOffshoreInterior(leg, default));
        Assert.True(searches > 0);
        searches = 0;
        Assert.Null(refiner.TryOffshoreConnection(A, B, 96, default));
        Assert.Equal(6, searches);
        searches = 0;
        GeoPoint[] departure = [new(-30, -139.55), new(-30, -139.5), B];
        Assert.Equal(departure, refiner.ImproveTerminalTransition(departure, default));
        Assert.True(searches > 0);
    }

    [Fact]
    public void A_local_search_rejects_a_blocked_grid_or_a_candidate_outside_the_distance_limit()
    {
        var island = new GeometryFactory().ToGeometry(new Envelope(-139.54, -139.46, -29.96, -29.9));
        var geography = new StrictGeography([island]);
        var blocked = new CoastalPathFinder((_, _, _) => false);
        GeoPoint[] input = [A, B];
        var searches = 0;
        var refiner = new OpenSeaClearanceRefiner(new Coastline([]), geography, (_, a, b, token) =>
        {
            searches++;
            return blocked.Find(a, b, token);
        });
        Assert.Equal(input, refiner.RefineLocalClearance(input, default));
        Assert.True(searches > 0);
        var longBank = new GeometryFactory().ToGeometry(new Envelope(-139.7, -131.3, -29.98, -29.95));
        var longLeg = new[] { A, new GeoPoint(-30, -131) };
        var longCoast = new StrictGeography([longBank]);
        Assert.True(longCoast.HasOffshoreClearance(A, A, default));
        Assert.True(longCoast.HasOffshoreClearance(longLeg[1], longLeg[1], default));
        Assert.False(longCoast.HasOffshoreClearance(A, longLeg[1], default));
        var outOfRange = new OpenSeaClearanceRefiner(new Coastline([]), longCoast,
            (_, _, _, _) => throw new InvalidOperationException("Over-budget leg reached the local search"));
        Assert.Same(longLeg, outOfRange.RefineLocalClearance(longLeg, default));
        var overlong = new OpenSeaClearanceRefiner(new Coastline([]), geography, (_, a, b, _) =>
            [a, new GeoPoint(-34, -139.5), b]);
        Assert.Equal(input, overlong.RefineLocalClearance(input, default));
        var interrupted = new Stops<GeoPoint>(input, _ => { });
        using var caller = new CancellationTokenSource();
        var visits = 0;
        var controlled = new StrictGeography(_ =>
        {
            if (++visits == 2) caller.Cancel();
            return [];
        });
        var aborted = Assert.Throws<OperationCanceledException>(() =>
            new OpenSeaClearanceRefiner(new Coastline([]), controlled).RefineLocalClearance(interrupted, caller.Token));
        Assert.Equal(caller.Token, aborted.CancellationToken);
    }

    [Fact]
    public void An_offshore_corridor_rejects_an_overlong_join_and_checks_the_search_token()
    {
        var samples = OpenSeaClearanceRefiner.SampleRoute([A, B]);
        var checkedEdges = 0;
        var refiner = new OpenSeaClearanceRefiner(new Coastline([]), new StrictGeography([]), (finder, a, b, budget) =>
        {
            checkedEdges++;
            return [a, new GeoPoint(-36, -139.5), b];
        });
        Assert.Null(refiner.TryOffshoreCorridor(samples, default));
        Assert.Equal(1, checkedEdges);
        var error = Assert.Throws<OperationCanceledException>(() =>
            new OpenSeaClearanceRefiner(new Coastline([]), new StrictGeography([])).TryOffshoreCorridor(samples, Stopped));
        Assert.True(error.CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public void Expired_primary_deadline_rethrows_the_original_uncertainty_and_an_unreachable_anchor_fails_both_grids()
    {
        var failure = new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
        var reads = 0;
        var points = new Stops<GeoPoint>([A, B], _ => { reads++; throw failure; });
        Assert.Same(failure, Assert.Throws<MaritimeRouteUnavailableException>(() =>
            StrictCoordinateRouteRefiner.Refine(points, default, schedule: (deadline, _) => deadline.Cancel())));
        Assert.Equal(1, reads);
        var land = new GeoPoint(51.51, -0.12);
        var missing = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            StrictCoordinateRouteRefiner.Refine([A, land], default));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, missing.Reason);
        Assert.Equal(new[] { A, B }, StrictCoordinateRouteRefiner.Refine([A, B], default));
    }

    [Fact]
    public void Nonoverlapping_waterway_ranges_and_distant_channel_joins_retain_separate_guides()
    {
        var bend = new GeoPoint(-30, -139.5);
        var river = new ApproachWaterway([A, bend, B]);
        var departure = new PortApproachDefinition([], [A, bend], Waterway: river, WaterwayEnd: 1);
        var arrival = new PortApproachDefinition([], [B], Waterway: river, WaterwayStart: 2);
        Assert.Null(PortApproachCatalog.SharedHarbourApproach(departure, arrival));
        Assert.Null(PortApproachCatalog.SharedHarbourApproach(arrival, departure));
        Assert.Equal(new[] { A, bend, B }, PortApproachCatalog.SharedHarbourApproach(
            departure with { Guide = [A, bend, B], WaterwayEnd = 2 }, arrival));
        var port = CountryApproachLoader.Load().First(d => d.Waterway is not null && d.Guide is { Count: > 0 }).Guide![0];
        var guide = PortApproachCatalog.HarbourApproach(port)!;
        Assert.NotEmpty(PortApproachCatalog.MainChannel(port)!);
        var coast = new CoastalRouteRefiner(new Coastline([]));
        Assert.Null(coast.JoinRiver(A, port, [A], guide, default));
        Assert.Null(coast.JoinChannel(A, port, guide, true, default));
    }

    [Fact]
    public void Approach_search_propagates_cancellation_and_rejects_a_disconnected_fix()
    {
        var blocked = new CoastalPathFinder((_, _, _) => false);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            blocked.TryFollowApproach([A, B], B, Stopped)).CancellationToken);
        Assert.Null(blocked.TryFollowApproach([A, B], B, default));
    }

    [Fact]
    public void Expired_attachment_retries_the_checked_network_after_a_blocked_regional_connection()
    {
        var port = new GeoPoint(59.333333, 18.05);
        var berth = PortApproachCatalog.HarbourApproach(port)![0];
        var island = new GeometryFactory().ToGeometry(new Envelope(berth.Longitude - 0.001, berth.Longitude + 0.001,
            berth.Latitude - 0.001, berth.Latitude + 0.001));
        foreach (var expireRegional in new[] { false, true })
        {
            var windows = new List<TimeSpan>();
            var refiner = new CoastalRouteRefiner(new Coastline([island]), (source, window) =>
            {
                windows.Add(window);
                if (windows.Count == 1 || expireRegional) source.Cancel();
            });

            var failure = Assert.Throws<MaritimeRouteUnavailableException>(() => refiner.Refine([A, B], A, port, default));
            Assert.Equal(new[] { TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(2) }, windows);
            Assert.Equal(MaritimeRouteFailure.NoPath, failure.Reason);
            Assert.Equal(berth, failure.Data["ApproachTo"]);
        }
    }

    [Fact]
    public void A_blocked_directory_guide_preserves_the_checked_approach_on_each_retry()
    {
        var target = PortApproachCatalog.HarbourApproach(new(59.333333, 18.05))![0];
        var island = new GeometryFactory().ToGeometry(new Envelope(target.Longitude - 0.001, target.Longitude + 0.001,
            target.Latitude - 0.001, target.Latitude + 0.001));
        var refiner = new CoastalRouteRefiner(new Coastline([island]));
        Assert.True(PortApproachCatalog.IsApproachWaypoint(target));
        var regional = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            refiner.Refine([target, A], A, B, default));
        Assert.Equal(MaritimeRouteFailure.NoPath, regional.Reason);
        Assert.Equal(target, regional.Data["ApproachTo"]);
        Assert.Equal(A, regional.Data["ApproachFrom"]);
        var shoreline = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            refiner.Refine([], A, new(59.333333, 18.05), default));
        Assert.Equal(MaritimeRouteFailure.NoPath, shoreline.Reason);
        Assert.Equal(target, shoreline.Data["ApproachTo"]);
        Assert.Equal(new[] { A, B }, refiner.Refine([], A, B, default));
    }

    [Fact]
    public void A_closed_terminal_basin_never_returns_an_unchecked_destination()
    {
        var factory = new GeometryFactory();
        var mainland = factory.ToGeometry(new Envelope(-139.1, -138.9, -30.1, -29.9));
        var dock = factory.ToGeometry(new Envelope(-139.002, -138.998, -30.002, -29.998));
        var refiner = new CoastalRouteRefiner(new Coastline([mainland], [dock]));
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            refiner.Refine([], A, B, default, true, true));
        Assert.Equal(MaritimeRouteFailure.NoPath, failure.Reason);
        Assert.Equal(A, failure.Data["ApproachFrom"]);
        Assert.Equal(B, failure.Data["ApproachTo"]);
        Assert.Equal(new[] { A, B }, new CoastalRouteRefiner(new Coastline([])).Refine([], A, B, default, true, true));
    }

    [Fact]
    public void A_bad_middle_join_cannot_be_published_or_silently_reversed()
    {
        var mid = new GeoPoint(-30, -139.5);
        var calculator = new RouteCalculator(MaritimeGraphBuilder.Build([new NetworkLine([A, mid, B], null)]));
        ResolvedRouteStop[] stops = [new(A, false), new(mid, false), new(B, false)];
        var failure = Assert.Throws<InvalidOperationException>(() => calculator.CalculatePath(stops,
            System.Diagnostics.Stopwatch.GetTimestamp(), default, [A, B], null));
        Assert.Contains("do not join", failure.Message);
        Assert.Equal(new[] { A, mid, B }, calculator.Calculate(stops, default).Points);
    }

    [Fact]
    public void Exact_water_in_the_shoreline_margin_fails_before_network_attachment()
    {
        var map = StrictGeography.Shared;
        double land = -0.12;
        double sea = 1.05;
        for (var i = 0; i < 20; i++)
        {
            var midpoint = (sea + land) / 2;
            if (map.ClassifyExact(new(51.5, midpoint)) == GeographicPlacement.Water) sea = midpoint;
            else land = midpoint;
        }
        var margin = new GeoPoint(51.5, sea);
        Assert.Equal(GeographicPlacement.Water, map.ClassifyExact(margin));
        Assert.False(map.CanTravel(margin, margin));
        var calculator = new RouteCalculator(MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)]));
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            calculator.Calculate([new(margin, true), new(B, false)], default));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, failure.Reason);
        Assert.NotEmpty(calculator.Calculate([new(A, true), new(B, true)], default).Points);
    }

    [Fact]
    public void The_last_terminal_read_cancels_direct_and_snapped_calculations_before_dispatch()
    {
        foreach (var exact in new[] { false, true })
        {
            using var request = new CancellationTokenSource();
            var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)]);
            var calculator = new RouteCalculator(graph);
            var stops = new Stops<ResolvedRouteStop>([new(A, exact), new(B, exact)], index =>
            {
                if (index == 1) request.Cancel();
            });
            var dispatched = false;
            var aborted = Assert.Throws<OperationCanceledException>(() =>
                calculator.CalculatePath(stops, System.Diagnostics.Stopwatch.GetTimestamp(), request.Token, null,
                    _ => dispatched = true));
            Assert.False(dispatched);
            Assert.Equal(request.Token, aborted.CancellationToken);
            Assert.True(request.IsCancellationRequested);
        }
    }

    [Fact]
    public void Cancelling_after_the_graph_callback_stops_strict_combined_edge_validation()
    {
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)]);
        var router = new RouteCalculator(graph, requireGlobalIndex: true);
        using var caller = new CancellationTokenSource();
        var error = Assert.Throws<OperationCanceledException>(() =>
            router.CalculatePath([new(A, true), new(B, false)], System.Diagnostics.Stopwatch.GetTimestamp(),
                caller.Token, null, leg =>
                {
                    Assert.Equal(new[] { A, B }, leg);
                    caller.Cancel();
                }));
        Assert.Equal(caller.Token, error.CancellationToken);
    }

    [Fact]
    public void A_warning_enabled_mixed_leg_retains_the_uncertainty_flag_after_strict_repair_fails()
    {
        var inland = new GeoPoint(51.51, -0.12);
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, inland], null)]);
        ResolvedRouteStop[] pair = [new(A, true), new(inland, false)];
        var warning = new RouteCalculator(graph, warnOnLandIntersection: true).Calculate(pair, default);
        Assert.True(warning.ValidationUncertain);
        Assert.Equal(new[] { A, inland }, warning.Points);
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            new RouteCalculator(graph).Calculate(pair, default));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, failure.Reason);
    }

    [Fact]
    public void Strict_publication_rejects_out_of_coverage_legs_and_diagnostics_can_only_flag_them()
    {
        var incomplete = new RouteAssessment(0, 1, 0);
        var conflict = new RouteAssessment(1, 0, 0.5);
        var both = new RouteAssessment(1, 1, 0.5);
        foreach (var rejected in new[] { incomplete, both })
        {
            var uncovered = Assert.Throws<MaritimeRouteUnavailableException>(() => rejected.RequirePublishable(true));
            Assert.Equal(MaritimeRouteFailure.ValidationUncertain, uncovered.Reason);
        }
        Assert.Throws<MaritimeRouteUnavailableException>(() => conflict.RequirePublishable(false));
        conflict.RequirePublishable(true);
        new RouteAssessment(0, 0, 0).RequirePublishable(false);

        Assert.NotNull(GlobalLandReference.Shared);
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)], new Coastline([]));
        GeoPoint[] polar = [new(85, 1), new(85, 2)];
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var required = new RouteCalculator(graph, requireGlobalIndex: true);
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() => required.Finalizer.Complete(polar, 6, polar, started, default));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, failure.Reason);
        var diagnostic = new RouteCalculator(graph, requireGlobalIndex: true, warnOnLandIntersection: true);
        var missing = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            diagnostic.Finalizer.Complete(polar, 6, polar, started, default));
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, missing.Reason);
        var standalone = new RouteCalculator(graph).Finalizer.Complete(polar, 6, polar, started, default);
        Assert.True(standalone.ValidationUncertain);
        Assert.Equal(RouteValidationStatus.IncompleteCoverage, standalone.Status);
        Assert.Equal(polar, standalone.Points);
    }

    [Fact]
    public void The_arrival_check_rejects_a_truncated_water_leg_even_when_it_has_a_valid_departure()
    {
        var failed = Assert.Throws<MaritimeRouteUnavailableException>(() => CoastalRouteRefiner.RequireWaterArrival([A], B));
        Assert.Equal(MaritimeRouteFailure.NoPath, failed.Reason);
        CoastalRouteRefiner.RequireWaterArrival([A, B], B);
    }

    [Fact]
    public void A_discarded_candidate_with_an_impassable_named_vertex_cannot_poison_other_pairs()
    {
        // The fixture supplies its own coastline. Real Stockholm quays would move the synthetic endpoints.
        using var scope = OpenSeaClearanceConfiguration.Apply(new(OpenSeaClearanceConfiguration.ModeValue.Off, false, null));
        var guide = PortApproachCatalog.HarbourApproach(new(59.333333, 18.05))!;
        var blocked = guide[0];
        var from = blocked with { Longitude = blocked.Longitude - 0.2 };
        var to = blocked with { Longitude = blocked.Longitude + 0.2 };
        var island = new GeometryFactory().ToGeometry(new Envelope(blocked.Longitude - 0.001, blocked.Longitude + 0.001,
            blocked.Latitude - 0.001, blocked.Latitude + 0.001));
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([from, blocked, to], null)]);
        var recovery = new CoastalNetworkRecovery(graph, new Coastline([island]));
        var error = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            new CoastalRouteRefiner(new Coastline([island])).Refine([from, blocked, to], from, to, default));
        Assert.Equal(blocked, error.Data["ApproachTo"]);
        var result = Assert.IsAssignableFrom<IReadOnlyList<GeoPoint>>(recovery.TryFind(new(from, false), new(to, false), null, default));
        Assert.Equal(from, result[0]);
        Assert.Equal(to, result[^1]);
        Assert.DoesNotContain(blocked, result);
    }

    [Fact]
    public void Request_abort_during_a_clearance_scan_cannot_become_a_completed_repair()
    {
        using var request = new CancellationTokenSource();
        var reads = 0;
        var geography = new StrictGeography(_ =>
        {
            if (++reads == 2) request.Cancel();
            return [];
        });
        var refiner = new OpenSeaClearanceRefiner(new Coastline([]), geography);
        var cancelled = Assert.Throws<OperationCanceledException>(() => refiner.RefineLocalClearance([A, B], request.Token));
        Assert.Equal(request.Token, cancelled.CancellationToken);
        Assert.Equal(2, reads);
        Assert.Equal(new[] { A, B }, refiner.RefineLocalClearance([A, B], default));
    }

    [Fact]
    public void A_harbour_transition_cannot_hide_a_bank_beyond_the_transition_cutoff()
    {
        var pier = new GeometryFactory().ToGeometry(new Envelope(-140.01, -139.61, -29.99, -29.96));
        var geography = new StrictGeography([pier]);
        Assert.False(geography.HasOffshoreClearance(A, A, default));
        Assert.True(geography.HasOffshoreClearance(B, B, default));
        var attempts = 0;
        var refiner = new OpenSeaClearanceRefiner(new Coastline([]), geography, (_, a, b, _) =>
        {
            attempts++;
            return [a, new GeoPoint(-35, -139.5), b];
        });
        Assert.Equal(new[] { A, B }, refiner.RefineLocalClearance([A, B], default));
        Assert.True(attempts > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Exhausted_inshore_exit_search_preserves_the_narrow_channel_and_original_course(bool timedOut)
    {
        var factory = new GeometryFactory();
        var north = factory.ToGeometry(new Envelope(-140.1, -137, -29.98, -29.93));
        var south = factory.ToGeometry(new Envelope(-138.4, -137, -30.04, -30.02));
        var bounds = new Envelope(-145, -130, -40, -20);
        var bank = factory.ToGeometry(new Envelope(-139.4, -139.32, -30.5, -29.5));
        var coast = new Coastline([], shortcutValidationRegions: [(bounds, bank)], adaptiveClearanceRegions: [bounds]);
        var blocked = new CoastalPathFinder((_, _, _) => false);
        var tries = 0;
        var refiner = new OpenSeaClearanceRefiner(coast, new StrictGeography([north, south]), (_, a, b, budget) =>
        {
            tries++;
            return blocked.Find(a, b, timedOut ? Stopped : budget);
        });
        GeoPoint[] baseline = [A, B, new(-30, -138), new(-30, -137.5)];
        Assert.Equal(baseline, refiner.ImproveCoastBeforeNarrowPassage(baseline, default));
        Assert.True(tries > 0);
    }

    [Fact]
    public void Adjacent_corridor_samples_use_distinct_search_indices_and_water_checks_propagate_budget_expiry()
    {
        OpenSeaClearanceRefiner.Sample[] samples = [new(A, 0, true), new(new(-30, -139.5), 48, false), new(B, 96, true)];
        var refiner = new OpenSeaClearanceRefiner(new Coastline([]), new StrictGeography([]));
        Assert.Null(refiner.TryOffshoreCorridor([], default));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            refiner.TryOffshoreCorridor(samples, Stopped)).CancellationToken);
        Assert.Null(refiner.TryOffshoreCorridor([new(A, 0, true), new(A, 1, false), new(B, 2, true)], default));
        Assert.Null(refiner.TryOffshoreCorridor([new(A, 0, true), new(A, 1, false), new(B, 96, true)], default));
        var candidate = Assert.IsAssignableFrom<IReadOnlyList<GeoPoint>>(refiner.TryOffshoreCorridor(samples, default));
        Assert.Equal(A, candidate[0]);
        Assert.Equal(B, candidate[^1]);
        var error = Assert.Throws<OperationCanceledException>(() => refiner.Water(A, B, Stopped));
        Assert.Equal(Stopped, error.CancellationToken);
        Assert.True(refiner.Water(A, B, default));
    }

    [Fact]
    public void Exit_bearings_and_indirect_pairs_check_cancellation_before_committing_a_search_attempt()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var detour = new GlobalLandDetourRefiner(new GlobalLandReference(fixture.Path), new StrictGeography([]));
        var attempts = 0;
        var start = new GlobalLandDetourRefiner.OffshoreExit(A, [A], 0);
        var end = new GlobalLandDetourRefiner.OffshoreExit(B, [B], 0);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            detour.TryIndirectExits([(start, end)], 97, Stopped, ref attempts)).CancellationToken);
        Assert.Equal(0, attempts);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            GlobalLandDetourRefiner.ExitCandidates(A, B, Stopped).ToArray()).CancellationToken);
        Assert.Equal(39, GlobalLandDetourRefiner.ExitCandidates(A, B, default).Count());
        Assert.Equal(new[] { A, B }, detour.TryIndirectExits([(start, end)], 97, default, ref attempts));
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void Cancellation_after_sorting_a_window_leaves_the_route_unchanged()
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var detour = new GlobalLandDetourRefiner(new GlobalLandReference(fixture.Path), new StrictGeography([]));
        using var request = new CancellationTokenSource();
        var reads = 0;
        var source = new Stops<GeoPoint>([A, B], index =>
        {
            if (index == 1 && ++reads == 2) request.Cancel();
        });
        var repairs = 0;
        var answer = detour.ImproveClearanceSections(source, [], new HashSet<(GeoPoint, GeoPoint)>(), null,
            request.Token, ref repairs, out var deferred);
        Assert.True(request.IsCancellationRequested);
        Assert.False(deferred);
        Assert.Equal(0, repairs);
        Assert.Equal(new[] { A, B }, answer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_late_optional_interrupt_retains_fixed_vertices_for_corridor_and_deferred_local_work(bool local)
    {
        using var fixture = GlobalLandReferenceTests.TestIndex.Create([]);
        var route = new GeoPoint[] { A, new(-30, -136), new(-30, -135.5), new(-30, -135) };
        var links = new HashSet<(GeoPoint, GeoPoint)>();
        var target = local ? RepairStage.LocalClearance : RepairStage.JoinedCorridor;
        var interrupted = false;
        var detour = new GlobalLandDetourRefiner(new GlobalLandReference(fixture.Path), new StrictGeography([]),
            schedule: (_, _) => { },
            onStage: stage =>
            {
                if (stage != target) return;
                interrupted = true;
                throw new OperationCanceledException(Stopped);
            });
        var result = detour.Refine(route, [new(0, 0)], links, default, route.ToHashSet());
        Assert.Equal(route, result);
        Assert.True(interrupted);
    }
}
