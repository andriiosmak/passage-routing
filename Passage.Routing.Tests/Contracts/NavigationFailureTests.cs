using System.Text.Json;
using NetTopologySuite.Geometries;
using Passage.Routing.Algorithms;
using Passage.Routing.Approaches;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

[Trait("Category", "Unit")]
[Trait("Suite", "Exceptions")]
public sealed class NavigationFailureTests
{
    private static readonly GeoPoint A = new(0, 0);
    private static readonly GeoPoint B = new(0, 0.1);
    private static readonly GeoPoint C = new(0, 0.2);
    private static readonly CancellationToken Stopped = new(true);

    [Fact]
    public void Harbour_joins_preserve_both_ends_and_recheck_every_new_edge()
    {
        GeoPoint start = new(0, 0);
        GeoPoint end = new(0, 0.02);
        bool Clear(GeoPoint a, GeoPoint b, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return a == b || a.Latitude != 0 || b.Latitude != 0;
        }
        var path = CheckedHarbourJoin.Find(start, end, Clear, default);
        Assert.NotNull(path);
        Assert.Equal(start, path[0]);
        Assert.Equal(end, path[^1]);
        Assert.True(path.Count > 2);
        Assert.All(path.Zip(path.Skip(1)), edge => Assert.True(Clear(edge.First, edge.Second, default)));
        Assert.Equal(path, CheckedHarbourJoin.Find(end, start, Clear, default)!.Reverse());
        Assert.Null(CheckedHarbourJoin.Find(start, start, Clear, default));
        Assert.Null(CheckedHarbourJoin.Find(start, end, (_, _, _) => false, default));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var error = Assert.Throws<OperationCanceledException>(() => CheckedHarbourJoin.Find(start, end, Clear, cancelled.Token));
        Assert.Equal(cancelled.Token, error.CancellationToken);
    }

    [Fact]
    public void Missing_nodes_are_separate_from_disconnected_components()
    {
        var network = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null), new NetworkLine([C, C], null)]);
        foreach (var (from, to) in new[] { (A, C), (C, A) })
        {
            var error = Assert.Throws<MaritimeRouteUnavailableException>(() => MaritimePathFinder.Find(network, from, to, default));
            Assert.Equal(MaritimeRouteFailure.NoPath, error.Reason);
        }
        Assert.Equal(new[] { A, B }, MaritimePathFinder.Find(network, A, B, default));
    }

    [Fact]
    public void Cancellation_while_expanding_a_compacted_chain_preserves_caller_identity()
    {
        var network = MaritimeGraphBuilder.Build([new NetworkLine([A, B, C, new(0, 0.3)], null)]);
        var error = Assert.Throws<OperationCanceledException>(() => MaritimePathFinder.Find(network, B, C, Stopped));
        Assert.Equal(Stopped, error.CancellationToken);
        Assert.Equal(new[] { B, C }, MaritimePathFinder.Find(network, B, C, default));
    }

    [Fact]
    public void An_unusable_internal_edge_cannot_return_empty_water()
    {
        OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>> edges = new()
        {
            [0] = new() { [1] = new(1, []) },
            [1] = new() { [0] = new(1, [B]) }
        };
        var network = new MaritimeNetwork([], [], [A, B],
            new() { [MaritimeNetwork.Identity(A)] = 0, [MaritimeNetwork.Identity(B)] = 1 }, edges, edges, null);
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() => MaritimePathFinder.Find(network, A, B, default));
        Assert.Equal(MaritimeRouteFailure.NoPath, failure.Reason);
        Assert.Equal(new[] { B, A }, MaritimePathFinder.Find(network, B, A, default));
    }

    [Fact]
    public void A_corrupt_compacted_cycle_is_detected_before_publishing_an_attachment()
    {
        OrderedDictionary<int, OrderedDictionary<int, NetworkEdge>> source = new()
        {
            [0] = new() { [1] = new(1, [A]) },
            [1] = new() { [2] = new(1, [B]), [0] = new(1, [B]), [3] = new(1, [B]) },
            [2] = new() { [3] = new(1, [C]), [1] = new(1, [C]) },
            [3] = new() { [1] = new(1, [B]), [2] = new(1, [B]) },
        };
        var network = new MaritimeNetwork([], [], [A, B, C, new(0, 0.3)],
            new() { [MaritimeNetwork.Identity(A)] = 0, [MaritimeNetwork.Identity(B)] = 1 }, source, new(), null);
        var error = Assert.Throws<InvalidOperationException>(() => MaritimePathFinder.Find(network, A, B, default));
        Assert.Contains("cycle", error.Message);
        Assert.Empty(network.CopyGraph());
    }

    [Fact]
    public void No_coastal_connection_returns_null_only_for_optional_searches()
    {
        var finder = new CoastalPathFinder((a, b, _) => a == b && (a == A || a == B), (_, _, _) => 1);
        var error = Assert.Throws<MaritimeRouteUnavailableException>(() => finder.Find(A, B, default));
        Assert.Equal(MaritimeRouteFailure.NoPath, error.Reason);
        Assert.Null(finder.TryHarbourLeg(A, B, default));
        Assert.Null(finder.TryRegionalPassage(A, B, default));
        Assert.Null(finder.TryFindOffshoreShortcut(A, B, default));
        Assert.Null(finder.TryFindFineShortcut(A, B, 50, default));
        Assert.Null(finder.TryFindFineShortcut(A, new(0, 1), 500, default));
        var guide = PortApproachCatalog.HarbourApproach(new(59.333333, 18.05))!;
        Assert.Null(finder.TryHarbourLeg(guide[0], B, default));
        Assert.Equal(new[] { A, B }, new CoastalPathFinder((_, _, _) => true).Find(A, B, default));
    }

    [Fact]
    public void Optional_search_budget_is_distinct_from_request_cancellation()
    {
        var finder = new CoastalPathFinder((a, b, token) =>
        {
            // The local budget is passed to the water predicate inside the grid search.
            if (token.CanBeCanceled) throw new OperationCanceledException(token);
            return a == b;
        });
        Assert.Null(finder.TryHarbourLeg(A, B, default));
        Assert.Null(finder.TryFindFineShortcut(A, B, 40, default));
        var blocked = new CoastalPathFinder((a, b, _) => a == b);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() => blocked.Find(A, B, Stopped)).CancellationToken);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() => blocked.TryRegionalPassage(A, B, Stopped)).CancellationToken);
        Assert.Throws<OperationCanceledException>(() => blocked.TryFindFineShortcut(A, B, 40, Stopped));
        var clear = new CoastalPathFinder((_, _, _) => true);
        Assert.Equal(new[] { A, B }, clear.TryHarbourLeg(A, B, default));
        Assert.Null(clear.TryFindFineShortcut(A, B, 0, default));
        Assert.Equal(new[] { A, B }, clear.TryFindFineShortcut(A, B, 50, default));
    }

    [Fact]
    public void Strict_water_predicates_reject_out_of_domain_and_respect_cancelled_queries()
    {
        var sea = new StrictGeography([]);
        foreach (var invalid in new GeoPoint[] { new(80.0001, 0), new(-80.0001, 0), new(0, double.NaN), new(double.NaN, 0) })
        {
            Assert.False(sea.CanTravel(invalid, B));
            Assert.False(sea.CanTravel(B, invalid));
            Assert.False(sea.HasClearance(invalid, B, 0.1, default));
            Assert.False(sea.HasClearance(B, invalid, 0.1, default));
        }
        Assert.False(sea.IsNarrowPassage(new(81, -1), new(81, 0), default));
        Assert.True(sea.CanTravel(new(80, 0), new(80, 1)));
        Assert.True(sea.HasClearance(new(-80, 0), new(-80, 1), 0.1, default));
        Assert.False(sea.IsNarrowPassage(A, A, default));
        Assert.False(sea.IsNarrowPassage(A, B, default));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() => sea.CanTravel(A, B, Stopped)).CancellationToken);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() => sea.HasClearance(A, B, 1, Stopped)).CancellationToken);
    }

    [Fact]
    public void Strict_chord_and_shortcut_checks_fail_closed_on_land_or_missing_coverage()
    {
        var shore = new GeometryFactory().ToGeometry(new Envelope(0.04, 0.06, -0.02, 0.02));
        var geography = new StrictGeography([shore]);
        Assert.False(geography.CanTravel(A, B));
        Assert.False(geography.HasClearance(A, B, 1, default));
        Assert.True(geography.HasClearance(new(1, 0), new(1, 0.1), 1, default));
        // The same 15 m bank offset is permissible only on the chamber axis,
        // never past either gate. A 5 m offset must fail even inside the chamber.
        static bool AlongBank(double latitude, double longitude, double bankOffsetMetres)
        {
            var bank = new GeometryFactory().ToGeometry(new Envelope(
                longitude - .001, longitude + .001, latitude - .001, latitude - bankOffsetMetres / 111_200));
            return new StrictGeography([bank]).CanTravel(new(latitude, longitude), new(latitude, longitude + .00001));
        }
        Assert.True(AlongBank(53.893760000, 9.14570000, 15));
        Assert.False(AlongBank(53.893760000, 9.14570000, 5));
        Assert.False(AlongBank(53.89204000, 9.14210000, 15));
        Assert.False(AlongBank(53.89548000, 9.14930000, 15));
        Assert.False(AlongBank(53.89548000, 9.14930000, 24));
        Assert.True(AlongBank(53.89548000, 9.14930000, 26));

        var unavailable = new Coastline([], shortcutValidationRegions: []);
        Assert.False(unavailable.CanUseExtendedShortcut(A, B));
        Assert.False(unavailable.HasReferenceClearance(new(0, -179), new(0, 179), 0.1));
        Assert.False(unavailable.HasReferenceClearance(new(90, 0), new(90, 1), 1));
        var water = new Coastline([]);
        Assert.True(water.CanUseExtendedShortcut(A, B));
        Assert.True(water.HasReferenceClearance(A, B, 0.1));
    }

    [Fact]
    public void Unrelated_or_absent_guides_do_not_become_a_shared_river()
    {
        Assert.Null(PortApproachCatalog.SharedHarbourApproach(A, B));
        using var doc = JsonDocument.Parse("""{"ports":[{"name":"Synthetic","aliases":[[1,2]],"guide":[[1,2],[2,2]]}]}""");
        var port = Assert.Single(CountryApproachLoader.ReadCountry(doc.RootElement));
        Assert.Null(port.VerifiedFairwaySource);
        Assert.Equal(2, port.Guide!.Count);
    }

    [Fact]
    public void A_leg_cancelled_at_first_turn_does_not_use_the_rest_of_a_known_guide()
    {
        var marker = new GeoPoint(59.333333, 18.05);
        var guide = PortApproachCatalog.HarbourApproach(marker)!;
        marker = guide[0];
        Assert.Equal(marker, PortApproachCatalog.HarbourApproach(marker)![0]);
        Assert.True(guide.Count > 1);
        var denied = new CoastalPathFinder((_, _, _) => false);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            denied.TryHarbourLeg(marker, B, Stopped)).CancellationToken);
        var allowed = new CoastalPathFinder((a, b, _) => a == marker && b == guide[1]);
        Assert.Equal(new[] { marker, guide[1] }, allowed.TryHarbourLeg(marker, guide[1], default));
    }

    [Fact]
    public void Grid_iteration_and_shortening_observe_caller_cancellation()
    {
        var unavailable = new CoastalPathFinder((_, _, _) => false);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            unavailable.TryFindOffshoreShortcut(A, B, Stopped)).CancellationToken);
        using var source = new CancellationTokenSource();
        var cancelledOnSelection = new CoastalPathFinder((_, _, _) => true, (_, _, _) =>
        {
            source.Cancel();
            return 1;
        });
        Assert.Equal(source.Token, Assert.Throws<OperationCanceledException>(() =>
            cancelledOnSelection.Find(A, B, source.Token)).CancellationToken);
    }

    [Fact]
    public void Recovery_excludes_land_and_incomplete_reference_windows_and_retains_short_baselines()
    {
        var b = new GeoPoint(0, 0.1);
        var a = new GeoPoint(0, 0);
        var network = MaritimeGraphBuilder.Build([new NetworkLine([a, b], null)]);
        var box = new GeometryFactory().ToGeometry(new Envelope(-0.01, 0.01, -0.01, 0.01));
        var first = new ResolvedRouteStop(a, false);
        var last = new ResolvedRouteStop(b, false);
        foreach (var coast in new[] { new Coastline([box]), new Coastline([], shortcutValidationRegions: []) })
        {
            var recovery = new CoastalNetworkRecovery(network, coast);
            Assert.Null(recovery.TryFind(first, last, null, default));
            Assert.Null(recovery.TryFind(last, first, null, default));
        }
        var clear = new CoastalNetworkRecovery(network, new Coastline([]));
        Assert.Null(clear.TryFind(first, last, [a, b], default));
        var cancellation = Assert.Throws<OperationCanceledException>(() =>
            clear.TryFind(first, last, null, Stopped));
        Assert.True(cancellation.CancellationToken.IsCancellationRequested);
        Assert.Equal(new[] { a, b }, clear.TryFind(first, last, null, default));
    }

    [Fact]
    public void A_named_canal_cannot_be_used_as_its_own_bypass()
    {
        NetworkLine canal = new([A, B], "suez");
        var direct = MaritimeGraphBuilder.Build([canal]);
        Assert.Null(OptionalChannel.FindBypass(direct, [A], default));
        Assert.Null(OptionalChannel.FindBypass(direct, [A, B], default));
        var sea = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)]);
        Assert.Null(OptionalChannel.FindBypass(sea, [A, B], default));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            OptionalChannel.FindBypass(direct, [A, B], Stopped)).CancellationToken);
        var alternate = MaritimeGraphBuilder.Build([canal, new NetworkLine([A, C, B], null)]);
        Assert.Equal(new[] { A, C, B }, OptionalChannel.FindBypass(alternate, [A, B], default));
    }

    [Fact]
    public void Covered_land_and_absent_land_have_distinct_chord_results()
    {
        using var database = GlobalLandReferenceTests.TestIndex.Create([]);
        var reference = new GlobalLandReference(database.Path);
        var shelf = new GeometryFactory().ToGeometry(new Envelope(0.02, 0.06, -0.02, 0.02));
        var constrained = reference.ForSearch(new Coastline([shelf]));
        Assert.False(constrained.IsClear(A, B, 0, default));
        Assert.True(reference.ForSearch().IsClear(A, B, 0, default));
        var strict = reference.ForSearch(strict: true);
        Assert.False(strict.IsClear(new(51.51, -0.12), new(51.52, -0.12), 0, default));
        Assert.True(strict.IsClear(new(-30, -140), new(-30, -139), 0, default));
        Assert.False(strict.IsClear(new(84, 0), new(84, 0.2), 0, default));
        Assert.False(strict.IsClear(new(0, double.NaN), B, 0, default));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() => reference.Check(A, B, 0, Stopped)).CancellationToken);
    }

    [Fact]
    public void Water_checks_do_not_reuse_land_or_unknown_results_as_clear_water()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var global = new GlobalLandReference(file);
        var trial = global.ForSearch();
        Assert.False(trial.IsClear(A, B, 0, default));
        Assert.False(global.IsClear(new(85, 0), B, 0, default));
        Assert.False(global.Covers(new(double.NaN, 3), B));
        Assert.False(global.Covers(A, new(0, double.NaN)));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            global.Inspect(A, B, 0, Stopped)).CancellationToken);
        Assert.Equal(GlobalLandReference.SegmentStatus.Unavailable, global.Check(A, B, 0));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void A_named_terminal_and_a_land_mask_preserve_context_on_an_invalid_saved_guide()
    {
        var guide = PortApproachCatalog.HarbourApproach(new(59.333333, 18.05))!;
        var waypoint = guide.First(p => PortApproachCatalog.IsApproachWaypoint(p) && p != guide[0]);
        var obstruction = new GeometryFactory().ToGeometry(new Envelope(
            waypoint.Longitude - 0.00001, waypoint.Longitude + 0.00001,
            waypoint.Latitude - 0.00001, waypoint.Latitude + 0.00001));
        var calculator = new CoastalRouteRefiner(new Coastline([obstruction]));
        var error = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            calculator.Refine([waypoint], A, B, default));
        Assert.Equal(MaritimeRouteFailure.NoPath, error.Reason);
        Assert.Equal(waypoint, error.Data["ApproachTo"]);
        Assert.NotNull(error.Data["ApproachFrom"]);
        Assert.Equal(new[] { A, B }, calculator.Refine([], A, B, default));
    }

    [Fact]
    public void Recovery_rejects_incomplete_anchors_lost_passages_and_blocked_water()
    {
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, B, C], "suez")]);
        var recovery = new CoastalNetworkRecovery(graph, new Coastline([]));
        Assert.False(recovery.Valid([A], A, C, null, false, default));
        Assert.False(recovery.Valid([A, C], A, C, [A, B, C], false, default));
        Assert.True(recovery.Valid([A, B, C], A, C, [A, B, C], false, default));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            recovery.Valid([A, C], A, C, null, false, Stopped)).CancellationToken);
        var block = new GeometryFactory().ToGeometry(new Envelope(0.09, 0.11, -0.01, 0.01));
        var blocked = new CoastalNetworkRecovery(graph, new Coastline([block]));
        Assert.False(blocked.Valid([A, C], A, C, null, false, default));
    }

    [Fact]
    public void Disconnected_components_cannot_bridge_long_gaps_or_open_sea()
    {
        var recovery = new CoastalNetworkRecovery(MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)]), new Coastline([]));
        var first = new GeoPoint(-30, -140);
        var near = new GeoPoint(-30, -139.9);
        var far = new GeoPoint(-30, -137);
        CoastalNetworkRecovery.Attachment Node(GeoPoint p, int id) => new(p, [p], 0, id);
        Assert.True(StrictGeography.Shared.HasOffshoreClearance(first, near, default));
        Assert.Null(recovery.Connect(Node(first, 1), Node(near, 2), default));
        Assert.Null(recovery.Connect(Node(first, 1), Node(far, 2), default));
        Assert.Equal(new[] { first }, recovery.Connect(Node(first, 1), Node(first, 1), default));
    }

    [Fact]
    public void Rechecked_chords_reject_foreign_markers_obstructions_and_strict_land()
    {
        var sea = new Coastline([]);
        var block = new GeometryFactory().ToGeometry(new Envelope(0.09, 0.11, -0.01, 0.01));
        GeoPoint[] baseline = [A, B, C];
        Assert.False(RouteFinalizer.PreservesCheckedWater(baseline, [A, B with { IsPortReference = true }, C], sea, false, default));
        Assert.False(RouteFinalizer.PreservesCheckedWater(baseline, [A, C], new Coastline([block]), false, default));
        Assert.True(RouteFinalizer.PreservesCheckedWater(baseline, [A, C], sea, false, default));
        var city = new GeoPoint(51.51, -0.12);
        Assert.False(RouteFinalizer.PreservesCheckedWater(baseline, [A, city], sea, true, default));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            RouteFinalizer.PreservesCheckedWater(baseline, baseline, sea, false, Stopped)).CancellationToken);
        Assert.Null(RouteFinalizer.RestoreClearanceSection(baseline, [C, A], (0, 2)));
        Assert.Equal(baseline, RouteFinalizer.RestoreClearanceSection(baseline, [A, C], (0, 2)));
        Assert.Null(RouteFinalizer.FindClearanceRun([A, B], sea, default));
        Assert.Equal((0, 2), RouteFinalizer.FindClearanceRun(baseline, sea, default));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            RouteFinalizer.FindClearanceRun(baseline, sea, Stopped)).CancellationToken);
    }

    [Fact]
    public void Diagnostic_and_reconnection_scans_stop_before_the_first_database_query()
    {
        var reference = new GlobalLandReference(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
        var links = new HashSet<(GeoPoint, GeoPoint)>();
        GeoPoint[] leg = [A, B];
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            RouteFinalizer.CountGlobalLandViolations(leg, links, reference, Stopped, null, links)).CancellationToken);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            RouteFinalizer.DescribeGlobalLandViolations(leg, links, reference, Stopped, null, links)).CancellationToken);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            RouteFinalizer.ReconnectObstructedLegs(leg, new HashSet<GeoPoint>(), new Coastline([]), reference, Stopped)).CancellationToken);
        Assert.Equal(1, RouteFinalizer.CountGlobalLandViolations(leg, links, reference, default, null, links).Unavailable);
    }

    [Fact]
    public void Mapped_water_cannot_erase_structures_or_supply_a_vanishing_anchor()
    {
        var factory = new GeometryFactory();
        var land = factory.ToGeometry(new Envelope(-1, 1, -1, 1));
        var fairway = factory.ToGeometry(new Envelope(-0.1, 0.3, -0.1, 0.1));
        var pier = factory.ToGeometry(new Envelope(0.04, 0.06, -0.1, 0.1));
        Assert.True(new Coastline([land], [fairway]).CanTravel(A, B));
        var protectedCoast = new Coastline([land], [fairway], [pier]);
        Assert.False(protectedCoast.CanTravel(A, B));
        var sliver = factory.ToGeometry(new Envelope(0.049, 0.051, -0.0000001, 0.0000001));
        Assert.Null(protectedCoast.WaterAnchor(sliver, factory.CreatePoint(new Coordinate(0.05, 0))));
        Assert.NotNull(protectedCoast.WaterAnchor(fairway, factory.CreatePoint(new Coordinate(0, 0))));
    }

    [Fact]
    public void An_enclosed_directory_marker_uses_only_the_mapped_basin_when_the_shore_is_unreachable()
    {
        var factory = new GeometryFactory();
        var mainland = factory.ToGeometry(new Envelope(-6, 6, -6, 6));
        var basin = factory.ToGeometry(new Envelope(0.005, 0.008, -0.002, 0.002));
        // The four adjacent tiles cover every candidate just past the central tile,
        // but lie outside the five-degree local union window.
        var coast = new Coastline([mainland,
            factory.ToGeometry(new Envelope(-7, -5.9, -7, 7)),
            factory.ToGeometry(new Envelope(5.9, 7, -7, 7)),
            factory.ToGeometry(new Envelope(-7, 7, 5.9, 7)),
            factory.ToGeometry(new Envelope(-7, 7, -7, -5.9))], [basin]);
        Assert.Throws<MaritimeRouteUnavailableException>(() => coast.ResolvePort(A, shorelineOnly: true));
        var point = coast.ResolvePort(A);
        Assert.True(coast.IsWater(point));
        Assert.InRange(point.Longitude, 0.005, 0.008);
    }

    [Fact]
    public void Terminal_margin_never_interpolates_through_the_long_side_of_the_dateline()
    {
        var start = new GeoPoint(0, 179.5);
        var end = new GeoPoint(0, -179.5);
        var bank = new GeometryFactory().ToGeometry(new Envelope(179.4, 179.6, 0.12, 0.2));
        var strict = new StrictGeography([bank]);
        Assert.False(strict.HasOffshoreClearance(start, end, default));
        Assert.True(strict.HasClearance(start, end, 9.26, default));
        Assert.False(CoastalApproachShortener.HasOffshoreChordClearance(start, end, strict, default, false, false));
        Assert.False(CoastalApproachShortener.HasOffshoreChordClearance(start, end, strict, default, true, false));
        Assert.True(CoastalApproachShortener.HasOffshoreChordClearance(start, end, new StrictGeography([]), default, true, false));
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            CoastalApproachShortener.ImproveOffshoreDetours([A, B, C], A, C, new Coastline([]), Stopped, null, null)).CancellationToken);
    }

    [Fact]
    public void Expiring_recovery_searches_do_not_cancel_the_route_or_publish_an_unchecked_bridge()
    {
        using var request = new CancellationTokenSource();
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)]);
        var coast = new Coastline([]);
        var budgets = new List<TimeSpan>();
        var recovery = new CoastalNetworkRecovery(graph, coast, (source, delay) =>
        {
            budgets.Add(delay);
            source.Cancel();
        });
        Assert.Null(recovery.TryFind(new(A, false), new(B, false), null, request.Token));
        Assert.Equal(TimeSpan.FromSeconds(2), Assert.Single(budgets));
        var candidates = new[] { new CoastalNetworkRecovery.CandidateVertex(B, 11, 0) };
        var components = new HashSet<int> { 0 };
        Assert.Empty(recovery.Attachments(A, candidates, components, false, request.Token));
        Assert.Equal(TimeSpan.FromMilliseconds(150), budgets[^1]);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            recovery.Attachments(A, candidates, components, false, Stopped)).CancellationToken);
        var pier = new GeometryFactory().ToGeometry(new Envelope(0.04, 0.06, -0.01, 0.01));
        var blocked = new CoastalNetworkRecovery(graph, new Coastline([pier]), (source, delay) =>
        {
            budgets.Add(delay);
            source.Cancel();
        });
        Assert.Null(blocked.Connect(new(A, [A], 0, 0), new(B, [B], 0, 1), request.Token));
        Assert.Equal(TimeSpan.FromMilliseconds(300), budgets[^1]);
        Assert.False(request.IsCancellationRequested);
        Assert.Single(new CoastalNetworkRecovery(graph, coast).Attachments(A, candidates, components, false, request.Token));
    }

    [Fact]
    public void A_land_departure_rejects_one_attachment_but_a_water_departure_can_retry()
    {
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)]);
        var island = new GeometryFactory().ToGeometry(new Envelope(-0.01, 0.01, -0.01, 0.01));
        var recovery = new CoastalNetworkRecovery(graph, new Coastline([island]));
        var candidates = new[] { new CoastalNetworkRecovery.CandidateVertex(B, 11, 0) };
        var components = new HashSet<int> { 0 };
        Assert.Empty(recovery.Attachments(A, candidates, components, false, default));
        Assert.Equal(B, Assert.Single(recovery.Attachments(C, candidates, components, false, default)).Vertex);
    }

    [Fact]
    public void Projected_candidate_loop_checks_the_token_after_validating_edge_identities()
    {
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, B, C], null)]);
        var origin = new NetworkAttachment(A, A, B);
        var destination = new NetworkAttachment(C, B, C);
        Assert.Equal(Stopped, Assert.Throws<OperationCanceledException>(() =>
            ProjectedRouteFinder.FindBetweenEdges(graph, origin, destination, Stopped)).CancellationToken);
        Assert.Equal(new[] { A, B, C }, ProjectedRouteFinder.Find(graph, origin, destination, default));
    }

    [Fact]
    public void The_channel_comparison_keeps_the_verified_trip_after_timeout_or_no_path()
    {
        Assert.NotNull(GlobalLandReference.Shared);
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, B], "suez"), new NetworkLine([A, C, B], null)]);
        var router = new RouteCalculator(graph) { CompareAlternativeRoutes = true };
        var original = new RouteCalculation([A, B], 6);
        var calls = 0;
        var firstOnly = new RouteCalculator(graph).SelectPath((_, bypass, found) =>
        {
            calls++;
            Assert.Null(bypass);
            found!([A, B]);
            return original;
        }, System.Diagnostics.Stopwatch.GetTimestamp(), default);
        Assert.Same(original, firstOnly);
        Assert.Equal(1, calls);
        var failure = new MaritimeRouteUnavailableException(MaritimeRouteFailure.NoPath);
        using var request = new CancellationTokenSource();
        foreach (var failSearch in new[] { false, true })
        {
            using var timeout = new CancellationTokenSource();
            var attempts = 0;
            RouteCalculation Compute(CancellationToken token, IReadOnlyList<GeoPoint>? alternative, Action<IReadOnlyList<GeoPoint>>? found)
            {
                attempts++;
                if (alternative is null)
                {
                    found!([A, B]);
                    return original;
                }
                Assert.Equal(new[] { A, C, B }, alternative);
                Assert.NotEqual(request.Token, token);
                if (failSearch) throw failure;
                timeout.Cancel();
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("The comparison budget was not linked.");
            }
            Assert.Same(original, router.SelectPath(Compute, System.Diagnostics.Stopwatch.GetTimestamp(), request.Token,
                (comparison, _) => timeout.Token.Register(comparison.Cancel)));
            Assert.Equal(2, attempts);
            Assert.False(request.IsCancellationRequested);
        }
    }

    [Fact]
    public void A_rejected_channel_retries_only_when_a_real_bypass_exists()
    {
        var failure = new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
        var attempts = 0;
        RouteCalculation Compute(CancellationToken token, IReadOnlyList<GeoPoint>? alternative, Action<IReadOnlyList<GeoPoint>>? found)
        {
            attempts++;
            if (alternative is null)
            {
                found!([A, B]);
                throw failure;
            }
            Assert.Equal(new[] { A, C, B }, alternative);
            return new RouteCalculation(alternative, 18);
        }
        var channel = new NetworkLine([A, B], "suez");
        var closed = new RouteCalculator(MaritimeGraphBuilder.Build([channel]));
        Assert.Same(failure, Assert.Throws<MaritimeRouteUnavailableException>(() =>
            closed.SelectPath(Compute, System.Diagnostics.Stopwatch.GetTimestamp(), default)));
        Assert.Equal(1, attempts);
        var alternate = new RouteCalculator(MaritimeGraphBuilder.Build([channel, new NetworkLine([A, C, B], null)]));
        Assert.Equal(new[] { A, C, B }, alternate.SelectPath(Compute, System.Diagnostics.Stopwatch.GetTimestamp(), default).Points);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public void A_reference_only_network_leg_cannot_become_a_public_water_route()
    {
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A with { IsPortReference = true }, B], null)]);
        var service = new MaritimeRouteService(graph);
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            service.CalculateRoute([RouteStop.Port(0, 0), RouteStop.Port(0, 0.1)]));
        Assert.Equal(MaritimeRouteFailure.NoPath, failure.Reason);
        var valid = new MaritimeRouteService(MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)]));
        Assert.Equal(new[] { A, B }, Assert.Single(valid.CalculateRoute([RouteStop.Port(0, 0), RouteStop.Port(0, 0.1)]).Legs).WaterPoints);
    }

    [Fact]
    public void A_comparison_that_expires_on_return_cannot_replace_the_accepted_leg()
    {
        var network = MaritimeGraphBuilder.Build([new NetworkLine([A, B], "suez"), new NetworkLine([A, C, B], null)]);
        var original = new RouteCalculation([A, B], 20);
        var better = new RouteCalculation([A, C, B], 10);
        CancellationTokenSource? timer = null;
        RouteCalculation Search(CancellationToken token, IReadOnlyList<GeoPoint>? bypass, Action<IReadOnlyList<GeoPoint>>? found)
        {
            if (bypass is null)
            {
                found!([A, B]);
                return original;
            }
            Assert.Equal(new[] { A, C, B }, bypass);
            Assert.Equal(timer!.Token, token);
            timer.Cancel();
            return better;
        }
        Assert.True(OptionalChannel.PreferBypass(original, better));
        var result = new RouteCalculator(network) { CompareAlternativeRoutes = true }.SelectPath(Search, System.Diagnostics.Stopwatch.GetTimestamp(),
            default, (source, _) => timer = source);
        Assert.NotNull(timer);
        Assert.True(timer.IsCancellationRequested);
        Assert.Same(original, result);
    }

    [Fact]
    public void An_aborted_diagnostic_cannot_publish_a_warning_candidate()
    {
        using var scope = OpenSeaClearanceDiagnostics.BeginCase("cancel-warning");
        var error = Assert.Throws<OperationCanceledException>(() =>
            RouteFinalizer.PublishWarning([A, B], 6, "missing-coverage", "polar", 0, 1, Stopped));
        Assert.Equal(Stopped, error.CancellationToken);
        Assert.Empty(OpenSeaClearanceDiagnostics.CurrentEvents);
        var retry = RouteFinalizer.PublishWarning([A, B], 6, "missing-coverage", "polar", 0, 1, default);
        Assert.True(retry.ValidationUncertain);
        Assert.Equal("indexed-warning", Assert.Single(OpenSeaClearanceDiagnostics.CurrentEvents).Decision);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("required")]
    public async Task Indexed_startup_and_strict_completion_isolate_the_process_configuration(string mode)
    {
        // The shared index is lazy and the mode is read from the process environment.
        // Probe each host in a child so parallel voyages keep their actual verified index.
        const string isolated = "PASSAGE_TEST_INDEX_CHILD";
        var graph = MaritimeGraphBuilder.Build([new NetworkLine([A, B], null)], new Coastline([]));
        var calculator = new RouteCalculator(graph, requireGlobalIndex: mode == "missing");
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (Environment.GetEnvironmentVariable(isolated) is { } childMode)
        {
            Assert.Equal(mode, childMode);
            if (mode == "missing")
            {
                Assert.Null(GlobalLandReference.Shared);
                var startup = Assert.Throws<InvalidOperationException>(() => MaritimeRouteService.CreateIndexedDefault());
                Assert.Contains("global shoreline index", startup.Message);
                var route = Assert.Throws<InvalidOperationException>(() => calculator.Finalizer.Complete([A, B], 6, [A, B], now, default));
                Assert.Equal("Global shoreline index unavailable.", route.Message);
            }
            else
            {
                Assert.NotNull(GlobalLandReference.Shared);
                GeoPoint[] uncovered = [new(85, 1), new(85, 2)];
                var error = Assert.Throws<InvalidOperationException>(() =>
                    calculator.Finalizer.Complete(uncovered, 6, uncovered, now, default));
                Assert.Equal("Land intersection or missing coverage", error.Message);
            }
            return;
        }
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        var name = nameof(Indexed_startup_and_strict_completion_isolate_the_process_configuration);
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            start.ArgumentList.Add("vstest");
            start.ArgumentList.Add(typeof(NavigationFailureTests).Assembly.Location);
            start.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName~{name}&DisplayName~{mode}");
            start.ArgumentList.Add($"--ResultsDirectory:{directory.FullName}");
            start.ArgumentList.Add("--Logger:trx;LogFileName=child.trx");
            start.Environment[isolated] = mode;
            start.Environment["PASSAGE_OPEN_SEA_CLEARANCE_MODE"] = "Enabled";
            start.Environment["PASSAGE_REQUIRE_GLOBAL_ROUTE"] = "1";
            if (mode == "missing")
                start.Environment["PASSAGE_GLOBAL_LAND_INDEX_PATH"] = Path.Combine(directory.FullName, "missing.sqlite");
            using var process = System.Diagnostics.Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            finally
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            var log = await stdout + await stderr;
            Assert.True(process.ExitCode == 0, log);
            var report = System.Xml.Linq.XDocument.Load(Path.Combine(directory.FullName, "child.trx"));
            var result = Assert.Single(report.Descendants(), x => x.Name.LocalName == "UnitTestResult");
            Assert.Equal("Passed", (string?)result.Attribute("outcome"));
            Assert.Contains(mode, (string?)result.Attribute("testName"));
        }
        finally
        {
            directory.Delete(true);
        }
        Assert.NotNull(GlobalLandReference.Shared);
    }
}
