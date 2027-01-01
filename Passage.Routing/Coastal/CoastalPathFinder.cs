using Passage.Routing.Approaches;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;

namespace Passage.Routing.Coastal;

// Finds bounded local water-only detours; every grid edge and shortcut is checked against the coastline.
internal sealed class CoastalPathFinder
{
    private readonly int maximumVisited;
    private readonly Func<GeoPoint, CancellationToken, bool> isWater;
    private readonly Func<GeoPoint, GeoPoint, CancellationToken, bool> canTravel;
    private readonly Func<GeoPoint, GeoPoint, CancellationToken, double>? weightedDistance;
    private readonly double[] spacings;
    private readonly bool strictLocalSearch;
    private readonly bool coastalSearch;
    private readonly double? searchMarginKilometers;

    // Short mixed legs can lie entirely inside one harbour, far from the offshore graph.
    // Use the same strict and indexed edge tests during search and chord shortening.
    internal CoastalPathFinder(GlobalLandReference reference)
    {
        isWater = (point, token) => StrictGeography.Shared.ClassifyExact(point) == GeographicPlacement.Water;
        canTravel = (a, b, token) => reference.IsClear(a, b, 0, token);
        spacings = [0.0025, 0.001, 0.0005, 0.00025];
        maximumVisited = 2400;
    }

    internal List<GeoPoint>? TryFollowApproach(IReadOnlyList<GeoPoint> guide, GeoPoint gps, CancellationToken token)
    {
        var path = new List<GeoPoint> { guide[0] };
        for (var i = 1; i < guide.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var point = guide[i];
            if (!canTravel(path[^1], point, token)) break;
            if (point.Latitude == gps.Latitude && point.Longitude == gps.Longitude)
            {
                path.Add(gps);
                return path;
            }
            path.Add(point);
        }

        // A GPS fix inside a bay may be abeam of an early turn. Start at the
        // nearest checked junction so the boat need not leave and re-enter the bay.
        var nearest = Enumerable.Range(0, path.Count)
            .OrderBy(i => GeographicDistance.Kilometers(path[i], gps)).ToArray();
        foreach (var i in nearest)
        {
            if (!canTravel(path[i], gps, token)) continue;
            path.RemoveRange(i + 1, path.Count - i - 1);
            path.Add(gps);
            return path;
        }

        var join = nearest[0];
        if (GeographicDistance.Kilometers(path[join], gps) >= 25 ||
            TryHarbourLeg(path[join], gps, token) is not { } connection)
        {
            return null;
        }
        path.RemoveRange(join + 1, path.Count - join - 1);
        path.AddRange(connection.Skip(1));
        return path;
    }

    internal IReadOnlyList<GeoPoint>? TryHarbourLeg(GeoPoint port, GeoPoint coordinate, CancellationToken token)
    {
        if (canTravel(port, coordinate, token))
        {
            return [port, coordinate];
        }
        // A mapped entrance may have a much narrower opening than the network grid.
        // Try an exact join at each turn from the inside out, checking each traversed link.
        if (PortApproachCatalog.HarbourApproach(port) is { } guide && guide[0] == port)
        {
            for (var i = 1; i < guide.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (!canTravel(guide[i - 1], guide[i], token))
                {
                    break;
                }
                if (guide[i] == coordinate)
                {
                    return guide.Take(i).Append(coordinate).ToArray();
                }
                if (canTravel(guide[i], coordinate, token))
                {
                    return guide.Take(i + 1).Append(coordinate).ToArray();
                }
            }
        }
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(7));
        try
        {
            // Start near the scale of the clearance floor before trying the fine marina grid.
            foreach (var (spacing, limit) in new[] { (.0005, 2000), (.00025, 2000), (.00005, 700), (.001, 2000) })
            {
                if (Search(port, coordinate, spacing, budget.Token, limit, 3) is { } leg)
                {
                    return Shorten(leg, budget.Token);
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            // Leave the remaining request time for the network route.
        }
        return null;
    }

    internal CoastalPathFinder(Coastline coastline)
    {
        isWater = (point, _) => coastline.IsWater(point);
        canTravel = (start, end, _) => coastline.CanTravel(start, end);
        spacings = [0.01, 0.0025, 0.0005, 0.0001];
        coastalSearch = true;
        maximumVisited = 100_000;
    }

    internal CoastalPathFinder(StrictGeography geography, bool fineHarbours = false)
    {
        isWater = (point, token) => geography.ClassifyExact(point) == GeographicPlacement.Water;
        canTravel = geography.CanTravel;
        // Offshore clearance repairs need ocean-scale steps before the local coastal grid.
        // All edges and shortcuts use the same strict predicate, regardless of grid spacing.
        spacings = [0.25, 0.05, 0.01];
        strictLocalSearch = fineHarbours;
        maximumVisited = 10_000;
    }

    internal CoastalPathFinder(Func<GeoPoint, GeoPoint, CancellationToken, bool> preferredClearance)
    {
        isWater = (point, token) => preferredClearance(point, point, token);
        canTravel = preferredClearance;
        spacings = [0.1, 0.2];
        maximumVisited = 2_000;
    }

    internal CoastalPathFinder(
        Func<GeoPoint, GeoPoint, CancellationToken, bool> preferredClearance,
        double searchMarginKilometers,
        int maximumVisited,
        bool refineHeadland = false
    ) {
        isWater = (point, token) => preferredClearance(point, point, token);
        canTravel = preferredClearance;
        // A coarse grid can overshoot an island group and exceed the detour limit.
        // Headland repairs use the finer offshore grid with room for a full turn.
        spacings = refineHeadland ? [0.1] : searchMarginKilometers > 100 ? [0.5, 0.25, 0.1] : [0.25, 0.1];
        this.searchMarginKilometers = refineHeadland ? Math.Max(110, searchMarginKilometers) : searchMarginKilometers;
        this.maximumVisited = maximumVisited;
    }

    internal CoastalPathFinder(
        Func<GeoPoint, GeoPoint, CancellationToken, bool> checkedWater,
        Func<GeoPoint, GeoPoint, CancellationToken, double> cost
    ) {
        isWater = (point, token) => checkedWater(point, point, token);
        canTravel = checkedWater;
        weightedDistance = cost;
        spacings = [0.1, 0.05];
        maximumVisited = 2_500;
    }

    internal IReadOnlyList<GeoPoint> Find(GeoPoint start, GeoPoint end, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (weightedDistance is null && canTravel(start, end, token))
        {
            return start == end ? [start] : [start, end];
        }
        if (!isWater(start, token) || !isWater(end, token))
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.EndpointOnLand);
        }
        // An offshore graph attachment can be on the opposite side of an island.
        // Try a regional grid before spending the harbour grid on the entire span.
        // Both directions use the original water predicate, including during shortening.
        if (coastalSearch && GeographicDistance.Kilometers(start, end) > 30)
        {
            foreach (var step in new[] { 0.1, 0.05, 0.025 })
            {
                var forward = Search(start, end, step, token, 6000, 180);
                if (forward is not null) return Shorten(forward, token);
                var backward = Search(end, start, step, token, 6000, 180);
                if (backward is not null) return Shorten(backward.Reverse().ToArray(), token);
            }
        }
        // Short harbour connections can need finer exact-water grids than offshore repairs.
        double[] searchSpacings = strictLocalSearch && GeographicDistance.Kilometers(start, end) <= 20
            ? [0.01, 0.0025, 0.0005, 0.0001] : spacings;
        foreach (var spacing in searchSpacings)
        {
            var route = Search(start, end, spacing, token);
            if (route is not null)
            {
                return Shorten(route, token);
            }
            // A narrow entrance may be reachable only on the grid anchored at the other endpoint.
            // Try both anchors before moving to a much more expensive fine grid.
            var reverse = Search(end, start, spacing, token);
            if (reverse is not null)
            {
                return Shorten(reverse.Reverse().ToArray(), token);
            }
        }
        throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.NoPath);
    }

    internal IReadOnlyList<GeoPoint>? TryRegionalPassage(GeoPoint start, GeoPoint end, CancellationToken token)
    {
        if (canTravel(start, end, token)) return [start, end];
        foreach (var spacing in new[] { 0.025, 0.01 })
        {
            var path = Search(start, end, spacing, token, 30000, 180);
            if (path is not null) return Shorten(path, token);
        }
        return null;
    }

    // Coarse searches are sufficient for optional offshore detour improvements. Failure
    // leaves the already validated route intact, without retrying expensive harbour grids.
    internal IReadOnlyList<GeoPoint>? TryFindOffshoreShortcut(GeoPoint start, GeoPoint end, CancellationToken token)
    {
        foreach (var spacing in new[] { 0.05, 0.01 })
        {
            var route = Search(start, end, spacing, token, 10_000);
            if (route is not null)
            {
                return Shorten(route, token);
            }
            var reverse = Search(end, start, spacing, token, 10_000);
            if (reverse is not null)
            {
                return Shorten(reverse.Reverse().ToArray(), token);
            }
        }
        return null;
    }

    // A short, checked repair can round a tight bank or island without retaining a coarse-grid hook.
    internal IReadOnlyList<GeoPoint>? TryFindFineShortcut(GeoPoint start, GeoPoint end, double maximumKilometers, CancellationToken token)
    {
        var distance = GeographicDistance.Kilometers(start, end);
        if (distance > 80)
        {
            return null;
        }
        // With fewer than ten coarse cells across the leg, a narrow turn can
        // fall between grid nodes. Try the half-step before exhausting both
        // directions of the coarse grid, retaining every fallback resolution.
        double[] steps = distance switch
        {
            <= 4 => [0.0005, 0.0001],
            <= 11.1 => [0.005, 0.01, 0.0025, 0.0005],
            <= 20 => [0.01, 0.005, 0.0025, 0.0005],
            _ => [0.01, 0.0025]
        };
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromMilliseconds(2200));
        try
        {
            foreach (var spacing in steps)
            {
                foreach (var reverse in new[] { false, true })
                {
                    var route = Search(reverse ? end : start, reverse ? start : end, spacing, budget.Token, 4000);
                    if (route is null)
                    {
                        continue;
                    }
                    var shortened = Shorten(reverse ? route.Reverse().ToArray() : route, budget.Token);
                    if (GeographicDistance.NauticalMiles(shortened) * 1.852 <= maximumKilometers)
                    {
                        return shortened;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            // The optional course improvement has a bounded search cost.
        }
        return null;
    }

    private IReadOnlyList<GeoPoint>? Search(GeoPoint start, GeoPoint end, double spacing, CancellationToken token, int? visitLimit = null, double? regionalMargin = null)
    {
        var longitudeSpacing = spacing / Math.Max(0.15, Math.Cos(start.Latitude * Math.PI / 180));
        var longitudeDelta = Antimeridian.ShortestDelta(start.Longitude, end.Longitude);
        var targetX = longitudeDelta / longitudeSpacing;
        var targetY = (end.Latitude - start.Latitude) / spacing;
        var separation = GeographicDistance.Kilometers(start, end);
        var bounds = GridSearchBounds.Create(targetX, targetY, spacing, separation,
            weightedDistance is not null, regionalMargin ?? searchMarginKilometers);
        // Short harbour legs may have only one safe departure heading between two piers.
        // Add the intermediate 2:1 bearings without accepting any unchecked chord.
        var boundedSearch = regionalMargin.HasValue;
        var reach = boundedSearch ? 2 : 1;
        var weight = boundedSearch ? 2.5 : bounds.HeuristicWeight;
        var frontier = new PriorityQueue<(int X, int Y), double>();
        var costs = new Dictionary<(int X, int Y), double> { [(0, 0)] = 0 };
        var previous = new Dictionary<(int X, int Y), (int X, int Y)>();
        var closed = new HashSet<(int X, int Y)>();
        // A bank node can be reached from eight neighbours. Classify it once on
        // the coastal grid and retain the full segment test for every water edge.
        var waterNodes = coastalSearch ? new Dictionary<(int X, int Y), bool>() : null;
        (int X, int Y)? bestGoal = null;
        var bestGoalCost = double.PositiveInfinity;
        frontier.Enqueue((0, 0), separation);
        GeoPoint Point((int X, int Y) node) => new(start.Latitude + node.Y * spacing, start.Longitude + node.X * longitudeSpacing);
        List<GeoPoint> Route((int X, int Y) node)
        {
            var result = new List<GeoPoint> { end, Point(node) };
            while (previous.TryGetValue(node, out var parent))
            {
                node = parent;
                result.Add(Point(node));
            }
            result.Reverse();
            return result;
        }
        while (frontier.TryDequeue(out var current, out var priority))
        {
            token.ThrowIfCancellationRequested();
            if (bestGoal is not null && priority >= bestGoalCost)
            {
                return Route(bestGoal.Value);
            }
            if (!closed.Add(current))
            {
                continue;
            }
            if (closed.Count > (visitLimit ?? maximumVisited))
            {
                return bestGoal is null ? null : Route(bestGoal.Value);
            }
            var location = Point(current);
            if (((Math.Abs(current.X - targetX) <= 2 && Math.Abs(current.Y - targetY) <= 2) ||
                (boundedSearch && closed.Count % 32 == 1)) && canTravel(location, end, token))
            {
                if (weightedDistance is null)
                {
                    return Route(current);
                }
                var goalCost = costs[current] + weightedDistance(location, end, token);
                if (goalCost < bestGoalCost)
                {
                    bestGoal = current;
                    bestGoalCost = goalCost;
                }
            }
            for (var x = -reach; x <= reach; x++)
            {
                for (var y = -reach; y <= reach; y++)
                {
                    var next = (X: current.X + x, Y: current.Y + y);
                    if ((x % 2 == 0 && y % 2 == 0) || closed.Contains(next) ||
                        !bounds.Contains(next))
                    {
                        continue;
                    }
                    var point = Point(next);
                    if (point.Latitude is <= -89 or >= 89)
                    {
                        continue;
                    }
                    var cost = costs[current] + GeographicDistance.Kilometers(location, point);
                    if (costs.TryGetValue(next, out var old) && cost >= old) continue;
                    if (waterNodes is not null)
                    {
                        if (!waterNodes.TryGetValue(next, out var water))
                        {
                            water = isWater(point, token);
                            waterNodes.Add(next, water);
                        }
                        if (!water) continue;
                    }
                    if (canTravel(location, point, token))
                    {
                        if (weightedDistance is not null)
                        {
                            cost = costs[current] + weightedDistance(location, point, token);
                            if (costs.TryGetValue(next, out old) && cost >= old)
                            {
                                continue;
                            }
                        }
                        costs[next] = cost;
                        previous[next] = current;
                        frontier.Enqueue(next, cost + weight * GeographicDistance.Kilometers(point, end));
                    }
                }
            }
        }
        return bestGoal is null ? null : Route(bestGoal.Value);
    }

    private IReadOnlyList<GeoPoint> Shorten(IReadOnlyList<GeoPoint> points, CancellationToken token)
    {
        var result = new List<GeoPoint> { points[0] };
        double[]? costs = null;
        if (weightedDistance is not null)
        {
            costs = new double[points.Count];
            for (var i = 1; i < points.Count; i++)
            {
                costs[i] = costs[i - 1] + weightedDistance(points[i - 1], points[i], token);
            }
        }
        var index = 0;
        while (index < points.Count - 1)
        {
            token.ThrowIfCancellationRequested();
            // Bound visibility work in winding rivers: scanning from the destination at every
            // bend is quadratic in the fine-grid path length. Retaining extra vertices is safe.
            var next = Math.Min(points.Count - 1, index + 64);
            while (next > index + 1 && (!canTravel(points[index], points[next], token) ||
                (costs is not null && weightedDistance!(points[index], points[next], token) > costs[next] - costs[index] + 0.001)))
            {
                next--;
            }
            result.Add(points[next]);
            index = next;
        }
        return result;
    }
}
