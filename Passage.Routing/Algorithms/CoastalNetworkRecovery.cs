using Passage.Routing.Approaches;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;

namespace Passage.Routing.Algorithms;

// Tries other reachable network junctions when the traditional nearest attachment fails or takes a major detour.
internal sealed class CoastalNetworkRecovery(MaritimeNetwork network, Coastline coastline,
    Action<CancellationTokenSource, TimeSpan>? schedule = null)
{
    private readonly Action<CancellationTokenSource, TimeSpan> scheduleBudget =
        schedule ?? ((source, delay) => source.CancelAfter(delay));

    private const double MaximumAttachmentKilometers = 120;
    private const int MaximumNearbyVertices = 32;
    private const int MaximumAttachments = 4;
    private const double MinimumSavingKilometers = 20;
    private const double MinimumReversalSavingKilometers = 3;

    internal IReadOnlyList<GeoPoint>? TryFind(
        ResolvedRouteStop start,
        ResolvedRouteStop end,
        IReadOnlyList<GeoPoint>? baseline,
        CancellationToken token
    ) {
        if (start.Position.Latitude > end.Position.Latitude ||
            (start.Position.Latitude == end.Position.Latitude && start.Position.Longitude > end.Position.Longitude))
        {
            return TryFind(end, start, baseline?.Reverse().ToArray(), token)?.Reverse().ToArray();
        }
        var strict = start.IsCoordinate || end.IsCoordinate;
        var startGuide = start.IsCoordinate ? PortApproachCatalog.ExactApproach(start.Position) : PortApproachCatalog.HarbourApproach(start.Position);
        var endGuide = end.IsCoordinate ? PortApproachCatalog.ExactApproach(end.Position) : PortApproachCatalog.HarbourApproach(end.Position);
        var startWater = startGuide?[0] ?? start.Position;
        var endWater = endGuide?[0] ?? end.Position;
        // An unverified land-based directory marker cannot establish which harbour is intended.
        if (!coastline.IsWater(startWater) || !coastline.IsWater(endWater) || !coastline.HasShortcutCoverage(startWater, endWater))
        {
            return null;
        }
        var baselineKilometers = baseline is null ? double.PositiveInfinity : GeographicDistance.NauticalMiles(baseline) * 1.852;
        var directKilometers = GeographicDistance.Kilometers(startWater, endWater);
        var correctsReversal = baseline is not null && HasAvoidableReversal(baseline, token);
        if (baseline is not null && !correctsReversal &&
            (baselineKilometers < directKilometers * 1.5 || baselineKilometers - directKilometers < MinimumSavingKilometers))
        {
            return null;
        }

        // Searches are request-local and bounded. The caller's cancellation is never swallowed.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        scheduleBudget(budget, TimeSpan.FromSeconds(2));
        IReadOnlyList<GeoPoint>? best = null;
        try
        {
            var departure = Exit(start.Position, startGuide, strict);
            var arrival = Exit(end.Position, endGuide, strict);
            var startVertices = NearbyVertices(departure, budget.Token);
            var endVertices = NearbyVertices(arrival, budget.Token);
            var sharedComponents = startVertices.Select(vertex => vertex.Component).Intersect(endVertices.Select(vertex => vertex.Component)).ToHashSet();
            var starts = Attachments(departure, startVertices, sharedComponents, strict, budget.Token);
            var ends = Attachments(arrival, endVertices, sharedComponents, strict, budget.Token);
            var pairs = starts.SelectMany(a => ends.Select(b => (Start: a, End: b)))
                .OrderBy(pair => pair.Start.Component != pair.End.Component)
                .ThenBy(pair => pair.Start.Length + pair.End.Length + GeographicDistance.Kilometers(pair.Start.Vertex, pair.End.Vertex));
            var bestLength = baselineKilometers;
            var minimumSaving = correctsReversal ? MinimumReversalSavingKilometers : MinimumSavingKilometers;
            var refiner = new CoastalRouteRefiner(coastline);
            foreach (var pair in pairs)
            {
                budget.Token.ThrowIfCancellationRequested();
                try
                {
                    var middle = Connect(pair.Start, pair.End, budget.Token);
                    if (middle is null)
                    {
                        continue;
                    }
                    var connected = pair.Start.Points.Concat(middle.Skip(1)).Concat(pair.End.Points.Reverse().Skip(1)).ToArray();
                    var candidate = refiner.Refine(connected, start.Position, end.Position, budget.Token, start.IsCoordinate, end.IsCoordinate);
                    var length = GeographicDistance.NauticalMiles(candidate) * 1.852;
                    if (length >= bestLength || (baseline is not null && (baselineKilometers - length < minimumSaving ||
                        (!correctsReversal && length > baselineKilometers * 0.85))))
                    {
                        continue;
                    }
                    if (Valid(candidate, startWater, endWater, baseline, strict, budget.Token))
                    {
                        best = candidate;
                        bestLength = length;
                    }
                }
                catch (MaritimeRouteUnavailableException)
                {
                    // A candidate may belong to an isolated network component or have an obstructed route.
                }
            }
            return best;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return best;
        }
    }

    private GeoPoint Exit(GeoPoint port, IReadOnlyList<GeoPoint>? guide, bool strict)
    {
        if (!strict && PortApproachCatalog.AdditionalWaypoint(port) is { } waypoint && coastline.IsWater(waypoint))
        {
            return waypoint;
        }
        return guide?[^1] ?? port;
    }

    private IReadOnlyList<CandidateVertex> NearbyVertices(GeoPoint point, CancellationToken token)
    {
        var nearby = new List<CandidateVertex>();
        foreach (var vertex in network.Coordinates)
        {
            token.ThrowIfCancellationRequested();
            var distance = GeographicDistance.Kilometers(point, vertex);
            if (distance <= MaximumAttachmentKilometers && network.ContainsNode(network.GetNode(vertex)))
            {
                nearby.Add(new(vertex, distance, network.ComponentOf(vertex)));
            }
        }
        return nearby;
    }

    internal IReadOnlyList<Attachment> Attachments(
        GeoPoint point,
        IReadOnlyList<CandidateVertex> nearby,
        IReadOnlySet<int> sharedComponents,
        bool strict,
        CancellationToken token
    ) {
        // Avoid filling the bounded search with vertices from one dense, disconnected line or bearing.
        var ordered = nearby.GroupBy(vertex => (vertex.Component, Sector(point, vertex.Point)))
            .SelectMany(group => group.OrderBy(vertex => vertex.Distance).Select((vertex, rank) => (Vertex: vertex, Rank: rank)))
            .OrderBy(item => !sharedComponents.Contains(item.Vertex.Component)).ThenBy(item => item.Rank).ThenBy(item => item.Vertex.Distance)
            .Take(MaximumNearbyVertices);
        var result = new List<Attachment>();
        // Reject obstructed connections before they occupy a slot in the bounded candidate set.
        var finder = strict && OpenSeaClearanceConfiguration.RoutingIndex is { } reference
            ? new CoastalPathFinder(reference.ForSearch(coastline, strict: true))
            : new CoastalPathFinder(coastline);
        foreach (var (candidate, _) in ordered)
        {
            token.ThrowIfCancellationRequested();
            if (result.Count == MaximumAttachments)
            {
                break;
            }
            var vertex = candidate.Point;
            if (!coastline.HasShortcutCoverage(point, vertex) || !coastline.IsWater(vertex))
            {
                continue;
            }
            // First consider direct water links; a short local search may reach a vertex around a headland.
            IReadOnlyList<GeoPoint> connector;
            using var localBudget = CancellationTokenSource.CreateLinkedTokenSource(token);
            scheduleBudget(localBudget, TimeSpan.FromMilliseconds(150));
            try
            {
                connector = finder.Find(point, vertex, localBudget.Token);
            }
            catch (MaritimeRouteUnavailableException)
            {
                continue;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                continue;
            }
            var length = GeographicDistance.NauticalMiles(connector) * 1.852;
            if (length <= MaximumAttachmentKilometers && connector.Zip(connector.Skip(1)).All(edge => coastline.CanUseExtendedShortcut(edge.First, edge.Second)))
            {
                result.Add(new(vertex, connector, length, candidate.Component));
            }
        }
        return result;
    }

    private static int Sector(GeoPoint center, GeoPoint vertex)
    {
        var longitude = Antimeridian.ShortestDelta(center.Longitude, vertex.Longitude) * Math.Cos(center.Latitude * Math.PI / 180);
        return (int)Math.Floor((Math.Atan2(vertex.Latitude - center.Latitude, longitude) + Math.PI) / (Math.PI / 4)) % 8;
    }

    internal IReadOnlyList<GeoPoint>? Connect(Attachment start, Attachment end, CancellationToken token)
    {
        if (start.Vertex == end.Vertex)
        {
            return [start.Vertex];
        }
        if (start.Component == end.Component)
        {
            return MaritimePathFinder.Find(network, start.Vertex, end.Vertex, token);
        }
        // A missing local graph link may be bridged by a bounded, detailed water search.
        if (GeographicDistance.Kilometers(start.Vertex, end.Vertex) > MaximumAttachmentKilometers ||
            !coastline.HasShortcutCoverage(start.Vertex, end.Vertex))
        {
            return null;
        }
        // Repair coastal gaps, where a charted obstruction or a nearshore attachment explains
        // the missing link. A disconnected open-ocean network is still a topology failure.
        if (coastline.CanTravel(start.Vertex, end.Vertex) &&
            StrictGeography.Shared.HasOffshoreClearance(start.Vertex, end.Vertex, token))
        {
            return null;
        }
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        scheduleBudget(budget, TimeSpan.FromMilliseconds(300));
        try
        {
            var link = new CoastalPathFinder(coastline).Find(start.Vertex, end.Vertex, budget.Token);
            return GeographicDistance.NauticalMiles(link) * 1.852 <= MaximumAttachmentKilometers &&
                link.Zip(link.Skip(1)).All(edge => coastline.CanUseExtendedShortcut(edge.First, edge.Second)) ? link : null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return null;
        }
    }

    internal bool Valid(
        IReadOnlyList<GeoPoint> candidate,
        GeoPoint start,
        GeoPoint end,
        IReadOnlyList<GeoPoint>? baseline,
        bool strict,
        CancellationToken token
    ) {
        var water = candidate.Where(point => !point.IsPortReference).ToArray();
        if (water.Length < 2 || water[0] != start || water[^1] != end)
        {
            return false;
        }
        if (baseline is not null && !baseline.Where(Protected).SequenceEqual(candidate.Where(Protected)))
        {
            return false;
        }
        for (var i = 1; i < water.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            if (!coastline.CanUseExtendedShortcut(water[i - 1], water[i]) ||
                (strict && !StrictGeography.Shared.CanTravel(water[i - 1], water[i], token)))
            {
                return false;
            }
        }
        return !HasAvoidableReversal(water, token);
    }

    private bool Protected(GeoPoint point) => PortApproachCatalog.IsApproachWaypoint(point) || network.PassageWaypoints.Contains(point);

    private bool HasAvoidableReversal(IReadOnlyList<GeoPoint> points, CancellationToken token)
    {
        for (var i = 1; i < points.Count - 1; i++)
        {
            token.ThrowIfCancellationRequested();
            var before = points[i - 1];
            var turn = points[i];
            var after = points[i + 1];
            if (before.IsPortReference || turn.IsPortReference || after.IsPortReference || Protected(turn))
            {
                continue;
            }
            var a = GeographicDistance.Kilometers(before, turn);
            var b = GeographicDistance.Kilometers(turn, after);
            var chord = GeographicDistance.Kilometers(before, after);
            if (chord * chord < a * a + b * b && a + b - chord > MinimumReversalSavingKilometers &&
                coastline.CanUseExtendedShortcut(before, after))
            {
                return true;
            }
        }
        return false;
    }

    // Stores a verified water approach to one real vertex and its navigable cost.
    internal sealed record Attachment(GeoPoint Vertex, IReadOnlyList<GeoPoint> Points, double Length, int Component);

    // A nearby graph vertex with its connected-component identity before water validation.
    internal sealed record CandidateVertex(GeoPoint Point, double Distance, int Component);
}
