using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;

namespace Passage.Routing.Coastal;

// Improves an already valid route wherever there is room for an offshore detour.
internal sealed class OpenSeaClearanceRefiner(Coastline coastline, StrictGeography geography,
    Func<CoastalPathFinder, GeoPoint, GeoPoint, CancellationToken, IReadOnlyList<GeoPoint>>? search = null)
{
    private readonly Func<CoastalPathFinder, GeoPoint, GeoPoint, CancellationToken, IReadOnlyList<GeoPoint>> find =
        search ?? ((finder, start, end, token) => finder.Find(start, end, token));

    private const double ApproachTransitionKilometers = 28;
    private const double SampleKilometers = 25;
    private const double TransitionCheckKilometers = 8;
    private const double MaximumSearchKilometers = 700;
    private const double MaximumExtraKilometers = 150;
    private const double MaximumDistanceRatio = 1.5;
    private const double MaximumCorridorDistanceRatio = 2;
    private const double MaximumCorridorExtraKilometers = 200;
    private const double MinimumCorridorClearFraction = 0.35;
    private const double LargeReversalExcessKilometers = 3;

    // Preserve original vertices outside accepted replacement windows.
    internal sealed record Sample(GeoPoint Point, double Distance, bool Original);

    internal IReadOnlyList<GeoPoint> Refine(
        IReadOnlyList<GeoPoint> points,
        IReadOnlySet<GeoPoint> protectedPoints,
        IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks,
        CancellationToken token
    ) {
        if (points.Count < 2)
        {
            return points;
        }
        using var optionalBudget = CancellationTokenSource.CreateLinkedTokenSource(token);
        optionalBudget.CancelAfter(TimeSpan.FromMilliseconds(3000));
        try
        {
            // Anchor optional local grids consistently in both directions.
            IReadOnlyList<GeoPoint> improved;
            if (points[0].Latitude > points[^1].Latitude ||
                (points[0].Latitude == points[^1].Latitude && points[0].Longitude > points[^1].Longitude))
            {
                improved = RefineSections(points.Reverse().ToArray(), protectedPoints, protectedLinks, optionalBudget.Token).Reverse().ToArray();
            }
            else
            {
                improved = RefineSections(points, protectedPoints, protectedLinks, optionalBudget.Token);
            }
            // Offshore clearance must not reintroduce the large zigzags removed by coastal refinement.
            var originalReversals = LargeReversals(points);
            var preservesCourse = LargeReversals(improved).All(
                reversal => originalReversals.TryGetValue(reversal.Key, out var excess) && reversal.Value <= excess + 0.1
            );
            return preservesCourse ? improved : points;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            // The optional preference must not make an otherwise valid route unavailable.
            return points;
        }
    }

    private static Dictionary<GeoPoint, double> LargeReversals(IReadOnlyList<GeoPoint> points)
    {
        var reversals = new Dictionary<GeoPoint, double>();
        for (var i = 1; i < points.Count - 1; i++)
        {
            if (points[i - 1].IsPortReference || points[i].IsPortReference || points[i + 1].IsPortReference)
            {
                continue;
            }
            var incoming = GeographicDistance.Kilometers(points[i - 1], points[i]);
            var outgoing = GeographicDistance.Kilometers(points[i], points[i + 1]);
            var chord = GeographicDistance.Kilometers(points[i - 1], points[i + 1]);
            var excess = incoming + outgoing - chord;
            if (chord * chord < incoming * incoming + outgoing * outgoing && excess >= LargeReversalExcessKilometers)
            {
                reversals[points[i]] = Math.Max(reversals.GetValueOrDefault(points[i]), excess);
            }
        }
        return reversals;
    }

    private IReadOnlyList<GeoPoint> RefineSections(
        IReadOnlyList<GeoPoint> points,
        IReadOnlySet<GeoPoint> protectedPoints,
        IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks,
        CancellationToken token
    ) {
        var result = new List<GeoPoint> { points[0] };
        var start = 0;
        for (var end = 1; end < points.Count; end++)
        {
            token.ThrowIfCancellationRequested();
            var point = points[end];
            var besideReference = points[end - 1].IsPortReference || (end + 1 < points.Count && points[end + 1].IsPortReference);
            if (end != points.Count - 1 && !point.IsPortReference && !besideReference && !protectedPoints.Contains(point))
            {
                continue;
            }
            var section = points.Skip(start).Take(end - start + 1).ToArray();
            if (!points[start].IsPortReference && !point.IsPortReference &&
                !protectedLinks.Contains((points[start], point)) && !protectedLinks.Contains((point, points[start])))
            {
                result.AddRange(RefineSection(section, token).Skip(1));
            }
            else
            {
                result.AddRange(section.Skip(1));
            }
            start = end;
        }
        return result;
    }

    private IReadOnlyList<GeoPoint> RefineSection(IReadOnlyList<GeoPoint> points, CancellationToken token)
    {
        if (points.Any(point => coastline.HasAdaptiveClearanceCoverage(point, point)))
        {
            var verified = ImproveVerifiedIntervals(points, token);
            // An open coast leading to a narrow passage still needs offshore clearance.
            var outward = ImproveCoastBeforeNarrowPassage(verified, token);
            var inward = ImproveCoastBeforeNarrowPassage(outward.Reverse().ToArray(), token).Reverse().ToArray();
            if (!points.SequenceEqual(inward))
            {
                return ShortenPreferredClearance(inward, token);
            }
        }
        // Keep the established local repairs when they already reach open water. The broader
        // corridor search addresses voyages that remain entirely inside the coast's clearance band.
        var refined = RefineLocalClearance(points, token);
        var samples = SampleRoute(refined);
        var length = samples[^1].Distance;
        if (length >= 6 * StrictGeography.PreferredOffshoreClearanceKilometers && length <= MaximumSearchKilometers &&
            coastline.HasShortcutCoverage(refined[0], refined[^1]) &&
            !samples.Any(sample => ClearWithReference(sample.Point, sample.Point, StrictGeography.PreferredOffshoreClearanceKilometers, token)) &&
            TryOffshoreCorridor(samples, token) is { } corridor)
        {
            return corridor;
        }
        return refined;
    }

    // A successful clearance repair can leave redundant network vertices. Only replace
    // those vertices when the entire shorter chord satisfies the full offshore preference.
    internal IReadOnlyList<GeoPoint> ShortenPreferredClearance(IReadOnlyList<GeoPoint> points, CancellationToken token)
    {
        var result = new List<GeoPoint> { points[0] };
        for (var i = 0; i < points.Count - 1;)
        {
            var next = i + 1;
            if (coastline.HasAdaptiveClearanceCoverage(points[i], points[i]))
            {
                for (var j = Math.Min(i + 12, points.Count - 1); j > next; j--)
                {
                    token.ThrowIfCancellationRequested();
                    if (GeographicDistance.Kilometers(points[i], points[j]) <= MaximumSearchKilometers &&
                        coastline.HasAdaptiveClearanceCoverage(points[i], points[j]) &&
                        ClearWithReference(points[i], points[j], StrictGeography.PreferredOffshoreClearanceKilometers, token) &&
                        coastline.CanTravel(points[i], points[j]) && geography.CanTravel(points[i], points[j], token))
                    {
                        next = j;
                        break;
                    }
                }
            }
            result.Add(points[next]);
            i = next;
        }
        return result;
    }

    internal IReadOnlyList<GeoPoint> ImproveCoastBeforeNarrowPassage(IReadOnlyList<GeoPoint> points, CancellationToken token)
    {
        if (points.Count < 3 || !coastline.HasAdaptiveClearanceCoverage(points[0], points[^1]))
        {
            return points;
        }

        var samples = SampleRoute(points);
        var boundary = -1;
        for (var i = 1; i < samples.Count; i++)
        {
            if (geography.IsNarrowPassage(samples[i - 1].Point, samples[i].Point, token))
            {
                boundary = i - 1;
                break;
            }
        }
        if (boundary < 2 || samples[boundary].Distance < 6 * StrictGeography.PreferredOffshoreClearanceKilometers ||
            samples[boundary].Distance > MaximumSearchKilometers)
        {
            return points;
        }

        var original = samples.Take(boundary + 1).Select(sample => sample.Point).ToArray();
        if (original.Zip(original.Skip(1)).Skip(1).All(edge => geography.HasOffshoreClearance(edge.First, edge.Second, token)))
        {
            return points;
        }

        // Both ends may be in the transition band. Connect two checked offshore exits,
        // preserving the original guide and the narrower fairway beyond this interval.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromMilliseconds(1200));
        try
        {
            var start = original[0];
            var end = original[^1];
            var starts = FindOffshoreExits(start, budget.Token);
            var ends = FindOffshoreExits(end, budget.Token);
            var pairs = starts.SelectMany(a => ends.Select(b => new GeoPoint[] { start, a, b, end }))
                .OrderBy(GeographicDistance.NauticalMiles).ToArray();
            var maximumLength = samples[boundary].Distance * MaximumDistanceRatio;
            var candidate = pairs.FirstOrDefault(
                path => GeographicDistance.NauticalMiles(path) * 1.852 <= maximumLength &&
                    ClearWithReference(path[1], path[2], StrictGeography.PreferredOffshoreClearanceKilometers, budget.Token)
            );
            if (candidate is null)
            {
                var finder = new CoastalPathFinder(
                    (a, b, searchToken) => geography.HasOffshoreClearance(a, b, searchToken) && coastline.CanTravel(a, b)
                );
                foreach (var pair in pairs.Take(3))
                {
                    try
                    {
                        var middle = find(finder, pair[1], pair[2], budget.Token);
                        GeoPoint[] replacement = [start, .. middle, end];
                        if (GeographicDistance.NauticalMiles(replacement) * 1.852 <= maximumLength &&
                            middle.Zip(middle.Skip(1)).All(
                                edge => ClearWithReference(edge.First, edge.Second, StrictGeography.PreferredOffshoreClearanceKilometers, budget.Token)
                            ))
                        {
                            candidate = replacement;
                            break;
                        }
                    }
                    catch (MaritimeRouteUnavailableException)
                    {
                        // Try the next verified exit pair.
                    }
                }
            }
            if (candidate is null || !candidate.Zip(candidate.Skip(1)).All(
                edge => coastline.CanUseExtendedShortcut(edge.First, edge.Second) && geography.CanTravel(edge.First, edge.Second, budget.Token)
            ))
            {
                return points;
            }
            var complete = candidate.Concat(samples.Skip(boundary + 1).Where(sample => sample.Original).Select(sample => sample.Point)).ToArray();
            return LargeReversals(complete).Count <= LargeReversals(points).Count ? complete : points;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return points;
        }
    }

    // Search between clear offshore anchors before spending the budget on the rest of a voyage.
    // A narrower target is considered only across an actual constricted passage.
    internal IReadOnlyList<GeoPoint> ImproveVerifiedIntervals(IReadOnlyList<GeoPoint> points, CancellationToken token)
    {
        if (points.Count < 3 || !points.Any(point => coastline.HasAdaptiveClearanceCoverage(point, point)))
        {
            return points;
        }

        var result = SampleRoute(points).Select(sample => sample.Point).ToList();
        var retained = points.ToHashSet();
        foreach (var nauticalMiles in new[] { 10, 8, 7, 6, 5 })
        {
            var clearance = nauticalMiles * 1.852;
            var anchors = new List<int>();
            for (var i = 0; i < result.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (coastline.HasAdaptiveClearanceCoverage(result[i], result[i]) && ClearWithReference(result[i], result[i], clearance, token))
                {
                    anchors.Add(i);
                }
            }

            for (var interval = anchors.Count - 2; interval >= 0; interval--)
            {
                var left = anchors[interval];
                var right = anchors[interval + 1];
                if (!coastline.HasAdaptiveClearanceCoverage(result[left], result[right]))
                {
                    continue;
                }

                var original = result.GetRange(left, right - left + 1);
                var originalLength = GeographicDistance.NauticalMiles(original) * 1.852;
                if (originalLength > MaximumSearchKilometers || originalLength < clearance ||
                    original.Zip(original.Skip(1)).All(edge => ClearWithReference(edge.First, edge.Second, clearance, token)))
                {
                    continue;
                }

                if (nauticalMiles < 10 && !original.Zip(original.Skip(1)).Any(edge => geography.IsNarrowPassage(edge.First, edge.Second, token)))
                {
                    continue;
                }

                bool CheckedEdge(GeoPoint a, GeoPoint b, CancellationToken cancellationToken) =>
                    geography.HasClearance(a, b, clearance, cancellationToken) &&
                    coastline.CanTravel(a, b) && geography.CanTravel(a, b, cancellationToken);

                using var localBudget = CancellationTokenSource.CreateLinkedTokenSource(token);
                localBudget.CancelAfter(TimeSpan.FromMilliseconds(900));
                try
                {
                    var finder = new CoastalPathFinder(CheckedEdge);
                    var candidate = find(finder, original[0], original[^1], localBudget.Token);
                    var length = GeographicDistance.NauticalMiles(candidate) * 1.852;
                    if (length > originalLength * MaximumDistanceRatio || length - originalLength > MaximumExtraKilometers ||
                        !candidate.Zip(candidate.Skip(1)).All(edge => ClearWithReference(edge.First, edge.Second, clearance, localBudget.Token)))
                    {
                        continue;
                    }

                    var complete = result.Take(left).Where(retained.Contains).Concat(candidate)
                        .Concat(result.Skip(right + 1).Where(retained.Contains)).ToArray();
                    var originalReversals = LargeReversals(result.Where(retained.Contains).ToArray());
                    if (!LargeReversals(complete).All(
                        reversal => originalReversals.TryGetValue(reversal.Key, out var excess) && reversal.Value <= excess + 0.1
                    ))
                    {
                        continue;
                    }

                    result.RemoveRange(left, right - left + 1);
                    result.InsertRange(left, candidate);
                    retained.UnionWith(candidate);
                }
                catch (MaritimeRouteUnavailableException)
                {
                    // The next lower target is only eligible for a geographically constrained passage.
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    // Preserve the original validated leg when the bounded search cannot finish.
                }
            }
        }
        return result.Where(retained.Contains).ToArray();
    }

    internal IReadOnlyList<GeoPoint> RefineLocalClearance(IReadOnlyList<GeoPoint> points, CancellationToken token)
    {
        var start = points[0];
        var end = points[^1];
        var samples = SampleRoute(points);
        var length = samples[^1].Distance;
        if (length < StrictGeography.PreferredOffshoreClearanceKilometers)
        {
            return points;
        }
        var startTransition = !HasPreferredClearance(start, start, token);
        var endTransition = !HasPreferredClearance(end, end, token);

        bool InsideTransition(GeoPoint a, GeoPoint b) =>
            (startTransition && GeographicDistance.Kilometers(start, a) <= ApproachTransitionKilometers &&
                GeographicDistance.Kilometers(start, b) <= ApproachTransitionKilometers) ||
            (endTransition && GeographicDistance.Kilometers(end, a) <= ApproachTransitionKilometers &&
                GeographicDistance.Kilometers(end, b) <= ApproachTransitionKilometers);

        bool Preferred(GeoPoint a, GeoPoint b, CancellationToken cancellationToken)
        {
            if (InsideTransition(a, b) || HasPreferredClearance(a, b, cancellationToken))
            {
                return true;
            }
            // A transition boundary may bisect an edge. Check the portion outside it in short pieces.
            var distance = GeographicDistance.Kilometers(a, b);
            if (distance <= TransitionCheckKilometers ||
                (!InsideTransition(a, a) && !InsideTransition(b, b)))
            {
                return false;
            }
            var pieces = (int)Math.Ceiling(distance / TransitionCheckKilometers);
            var previous = a;
            for (var i = 1; i <= pieces; i++)
            {
                var next = i == pieces ? b : Interpolate(a, b, (double)i / pieces);
                if (!InsideTransition(previous, next) && !HasPreferredClearance(previous, next, cancellationToken))
                {
                    return false;
                }
                previous = next;
            }
            return true;
        }

        var violations = new bool[samples.Count - 1];
        var constrained = new bool[samples.Count - 1];
        for (var i = 0; i < violations.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var a = samples[i].Point;
            var b = samples[i + 1].Point;
            if (!Preferred(a, b, token))
            {
                constrained[i] = geography.IsNarrowPassage(a, b, token);
                violations[i] = !constrained[i];
            }
        }
        bool CandidateEdge(GeoPoint a, GeoPoint b, CancellationToken cancellationToken) =>
            HasPreferredClearance(a, b, cancellationToken)
                ? coastline.CanTravel(a, b)
                : Preferred(a, b, cancellationToken) && coastline.CanUseExtendedShortcut(a, b);

        // Short coastal voyages can be wholly inside overlapping terminal transitions even when
        // there is ample water beyond them. A checked offshore leg keeps those approaches
        // available while requiring a real excursion into the preferred clearance zone.
        var separation = GeographicDistance.Kilometers(start, end);
        if (startTransition && endTransition && separation >= 2 * StrictGeography.PreferredOffshoreClearanceKilometers &&
            separation < 6 * StrictGeography.PreferredOffshoreClearanceKilometers && coastline.HasShortcutCoverage(start, end) &&
            !samples.Zip(samples.Skip(1)).Any(edge => HasPreferredClearance(edge.First.Point, edge.Second.Point, token)) &&
            (coastline.HasAdaptiveClearanceCoverage(start, end) ||
                !samples.Zip(samples.Skip(1)).Any(edge => geography.IsNarrowPassage(edge.First.Point, edge.Second.Point, token))) &&
            (TryOffshoreLeg(start, end, length, Preferred, token) ?? TryOffshoreConnection(start, end, length, token)) is { } coastalRoute)
        {
            return coastalRoute;
        }
        // A terminal-only improvement must not consume the search budget needed to remove
        // a larger offshore excursion elsewhere in the section.
        if ((startTransition || endTransition) && LargeReversals(points).Values.All(excess => excess <= ApproachTransitionKilometers))
        {
            var departure = ImproveTerminalTransition(points, token);
            var arrival = ImproveTerminalTransition(departure.Reverse().ToArray(), token).Reverse().ToArray();
            var interior = ImproveOffshoreInterior(arrival, token);
            if (!points.SequenceEqual(interior))
            {
                return interior;
            }
        }
        if (!violations.Any(value => value))
        {
            return points;
        }

        var finder = new CoastalPathFinder(CandidateEdge);
        IReadOnlyList<GeoPoint>? Find(GeoPoint a, GeoPoint b, double originalLength)
        {
            if (originalLength > MaximumSearchKilometers || !CandidateEdge(a, a, token) || !CandidateEdge(b, b, token))
            {
                return null;
            }
            try
            {
                var candidate = find(finder, a, b, token);
                var candidateLength = GeographicDistance.NauticalMiles(candidate) * 1.852;
                if (candidateLength > originalLength * MaximumDistanceRatio ||
                    candidateLength - originalLength > MaximumExtraKilometers ||
                    !candidate.Zip(candidate.Skip(1)).All(
                        edge => CandidateEdge(edge.First, edge.Second, token) && geography.CanTravel(edge.First, edge.Second, token)
                    ))
                {
                    return null;
                }
                return candidate;
            }
            catch (MaritimeRouteUnavailableException)
            {
                return null;
            }
        }

        // A single bounded search across a short open-sea leg produces a coherent route around headlands.
        if (length <= MaximumSearchKilometers && !constrained.Any(value => value) && Find(start, end, length) is { } replacement)
        {
            return replacement;
        }

        // Longer voyages retain their existing ocean network. Replace only local runs of deficient clearance.
        var result = new List<GeoPoint>();
        var cursor = 0;
        for (var i = 0; i < violations.Length; i++)
        {
            if (!violations[i])
            {
                continue;
            }
            var left = Math.Max(i, cursor - 1);
            while (left > Math.Max(0, cursor - 1) && !constrained[left - 1] && !CandidateEdge(samples[left].Point, samples[left].Point, token))
            {
                left--;
            }
            var right = i + 1;
            while (right < violations.Length && !constrained[right] &&
                (violations[right] || !CandidateEdge(samples[right].Point, samples[right].Point, token)))
            {
                right++;
            }
            if (left > cursor && !constrained[left - 1] && CandidateEdge(samples[left - 1].Point, samples[left - 1].Point, token))
            {
                left--;
            }
            if (right < violations.Length && !constrained[right] && CandidateEdge(samples[right + 1].Point, samples[right + 1].Point, token))
            {
                right++;
            }
            var candidate = Find(samples[left].Point, samples[right].Point, samples[right].Distance - samples[left].Distance);
            if (candidate is not null && !constrained.Skip(left).Take(right - left).Any(value => value))
            {
                result.AddRange(samples.Skip(cursor).Take(Math.Max(0, left - cursor)).Where(sample => sample.Original).Select(sample => sample.Point));
                result.AddRange(result.Count > 0 && result[^1] == candidate[0] ? candidate.Skip(1) : candidate);
                cursor = right + 1;
            }
            i = right - 1;
        }
        if (cursor == 0)
        {
            return points;
        }
        result.AddRange(samples.Skip(cursor).Where(sample => sample.Original).Select(sample => sample.Point));
        return result;
    }

    // Detailed regional land can contain offshore islands missing from the coarse strict shoreline.
    private bool HasPreferredClearance(GeoPoint a, GeoPoint b, CancellationToken token) =>
        coastline.HasAdaptiveClearanceCoverage(a, b)
            ? ClearWithReference(a, b, StrictGeography.PreferredOffshoreClearanceKilometers, token)
            : geography.HasOffshoreClearance(a, b, token);

    // Do not approach additional shoreline unnecessarily when an exact stop already has
    // five nautical miles of clearance but falls short of the preferred ten.
    private bool PreservesTerminalClearance(GeoPoint terminal, GeoPoint exit, CancellationToken token)
    {
        const double transitionClearance = 5 * 1.852;
        return !coastline.HasAdaptiveClearanceCoverage(terminal, exit) ||
            !ClearWithReference(terminal, terminal, transitionClearance, token) ||
            ClearWithReference(terminal, exit, transitionClearance, token);
    }

    private bool ClearWithReference(GeoPoint a, GeoPoint b, double kilometers, CancellationToken token) =>
        geography.HasClearance(a, b, kilometers, token) && coastline.HasReferenceClearance(a, b, kilometers);

    internal bool Water(GeoPoint a, GeoPoint b, CancellationToken searchToken)
    {
        searchToken.ThrowIfCancellationRequested();
        return coastline.CanUseExtendedShortcut(a, b);
    }

    internal IReadOnlyList<GeoPoint>? TryOffshoreCorridor(IReadOnlyList<Sample> samples, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (samples.Count < 3) return null;
        // Move the attachment along the same checked approach if the first
        // grid alignment forces a long detour. Both searches use identical
        // offshore targets, route-length bounds, and shoreline validation.
        var transition = StrictGeography.PreferredOffshoreClearanceKilometers;
        return SearchCorridor(samples, transition, token)
            ?? (samples.Skip(1).SkipLast(1).Any(sample => sample.Original)
                ? SearchCorridor(samples, transition * 1.5, token)
                : null);
    }

    private IReadOnlyList<GeoPoint>? SearchCorridor(IReadOnlyList<Sample> samples, double transition, CancellationToken token)
    {
        var length = samples[^1].Distance;
        if (length <= 2 * transition) return null;
        var left = 1;
        while (left < samples.Count && samples[left].Distance < transition) left++;
        var right = left + 1;
        while (right < samples.Count && samples[right].Distance < length - transition) right++;
        if (right >= samples.Count) return null;
        GeoPoint Anchor(int index, double distance) => Interpolate(
            samples[index - 1].Point,
            samples[index].Point,
            (distance - samples[index - 1].Distance) / (samples[index].Distance - samples[index - 1].Distance)
        );
        var departure = Anchor(left, transition);
        var arrival = Anchor(right, length - transition);
        var costs = new Dictionary<(GeoPoint, GeoPoint), double>();
        double Cost(GeoPoint a, GeoPoint b, CancellationToken searchToken)
        {
            if (costs.TryGetValue((a, b), out var cached) || costs.TryGetValue((b, a), out cached))
            {
                return cached;
            }
            var distance = GeographicDistance.Kilometers(a, b);
            var clearance = StrictGeography.PreferredOffshoreClearanceKilometers;
            var weight = ClearWithReference(a, b, clearance, searchToken) ? 1 :
                ClearWithReference(a, b, clearance / 2, searchToken) ? 4 :
                ClearWithReference(a, b, clearance / 5, searchToken) ? 12 : 36;
            return costs[(a, b)] = distance * weight;
        }
        double IntegratedCost(GeoPoint a, GeoPoint b, CancellationToken searchToken)
        {
            var count = Math.Max(1, (int)Math.Ceiling(GeographicDistance.Kilometers(a, b) / 5));
            var cost = 0.0;
            var previous = a;
            for (var i = 1; i <= count; i++)
            {
                var next = i == count ? b : Interpolate(a, b, (double)i / count);
                cost += Cost(previous, next, searchToken);
                previous = next;
            }
            return cost;
        }
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromMilliseconds(2500));
        try
        {
            var path = find(new CoastalPathFinder(Water, Cost), departure, arrival, budget.Token);
            var prefix = samples.Take(left).Where(sample => sample.Original).Select(sample => sample.Point).ToArray();
            var suffix = samples.Skip(right).Where(sample => sample.Original).Select(sample => sample.Point).SkipWhile(point => point == arrival);
            var result = prefix.Concat(path).Concat(suffix).ToList();
            var lastPathIndex = prefix.Length + path.Count - 1;
            // Round coarse-grid right angles locally instead of exchanging one sharp turn for another.
            for (var i = Math.Max(1, prefix.Length); i <= lastPathIndex && i < result.Count - 1; i++)
            {
                var a = result[i - 1];
                var b = result[i];
                var c = result[i + 1];
                var incoming = GeographicDistance.Kilometers(a, b);
                var outgoing = GeographicDistance.Kilometers(b, c);
                var chord = GeographicDistance.Kilometers(a, c);
                if (chord * chord >= incoming * incoming + outgoing * outgoing || incoming + outgoing - chord <= LargeReversalExcessKilometers)
                {
                    continue;
                }
                foreach (var fraction in new[] { 0.45, 0.3, 0.15 })
                {
                    var trim = Math.Min(incoming, outgoing) * fraction;
                    var before = Interpolate(b, a, trim / incoming);
                    var after = Interpolate(b, c, trim / outgoing);
                    if (Water(before, after, budget.Token) && geography.CanTravel(before, after, budget.Token) &&
                        IntegratedCost(before, after, budget.Token) <= (IntegratedCost(before, b, budget.Token) + IntegratedCost(b, after, budget.Token)) * 1.1)
                    {
                        result[i] = before;
                        result.Insert(++i, after);
                        lastPathIndex++;
                        break;
                    }
                }
            }
            var candidateLength = GeographicDistance.NauticalMiles(result) * 1.852;
            if (candidateLength > length * MaximumCorridorDistanceRatio || candidateLength - length > MaximumCorridorExtraKilometers ||
                !path.Zip(path.Skip(1)).All(edge => geography.CanTravel(edge.First, edge.Second, budget.Token)))
            {
                return null;
            }
            var clearRun = 0.0;
            var longestClearRun = 0.0;
            foreach (var (a, b) in result.Zip(result.Skip(1)))
            {
                clearRun = ClearWithReference(a, b, StrictGeography.PreferredOffshoreClearanceKilometers, budget.Token)
                    ? clearRun + GeographicDistance.Kilometers(a, b) : 0;
                longestClearRun = Math.Max(longestClearRun, clearRun);
            }
            // An optional detour must reach a meaningful continuous offshore corridor.
            return longestClearRun >= Math.Max(2 * StrictGeography.PreferredOffshoreClearanceKilometers, length * MinimumCorridorClearFraction) ? result : null;
        }
        catch (MaritimeRouteUnavailableException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return null;
        }
    }

    // Repair each deficient interval between already-clear offshore points. A successful
    // harbour exit on one end must not leave an unrelated headland close to the route.
    internal IReadOnlyList<GeoPoint> ImproveOffshoreInterior(IReadOnlyList<GeoPoint> points, CancellationToken token)
    {
        var samples = SampleRoute(points);
        var result = new List<GeoPoint>();
        var cursor = 0;
        var previousClear = -1;
        bool ClearOffshore(GeoPoint a, GeoPoint b, CancellationToken cancellationToken) =>
            geography.HasOffshoreClearance(a, b, cancellationToken) && coastline.CanUseExtendedShortcut(a, b);
        var finder = new CoastalPathFinder(ClearOffshore);
        for (var i = 0; i < samples.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (!geography.HasOffshoreClearance(samples[i].Point, samples[i].Point, token))
            {
                continue;
            }
            var left = previousClear;
            previousClear = i;
            if (left < 0 || samples[i].Distance - samples[left].Distance > MaximumSearchKilometers ||
                !coastline.HasShortcutCoverage(samples[left].Point, samples[i].Point))
            {
                continue;
            }
            var interval = samples.Skip(left).Take(i - left + 1).ToArray();
            var edges = interval.Zip(interval.Skip(1));
            if (edges.All(edge => geography.HasOffshoreClearance(edge.First.Point, edge.Second.Point, token)) ||
                edges.Any(edge => geography.IsNarrowPassage(edge.First.Point, edge.Second.Point, token)))
            {
                continue;
            }
            using var localBudget = CancellationTokenSource.CreateLinkedTokenSource(token);
            localBudget.CancelAfter(TimeSpan.FromMilliseconds(800));
            try
            {
                var candidate = find(finder, samples[left].Point, samples[i].Point, localBudget.Token);
                var originalLength = samples[i].Distance - samples[left].Distance;
                var candidateLength = GeographicDistance.NauticalMiles(candidate) * 1.852;
                if (candidateLength > originalLength * MaximumDistanceRatio || candidateLength - originalLength > MaximumExtraKilometers)
                {
                    continue;
                }
                result.AddRange(samples.Skip(cursor).Take(Math.Max(0, left - cursor)).Where(sample => sample.Original).Select(sample => sample.Point));
                result.AddRange(result.Count > 0 && result[^1] == candidate[0] ? candidate.Skip(1) : candidate);
                cursor = i + 1;
            }
            catch (MaritimeRouteUnavailableException)
            {
                // An independently clear offshore alternative was not available for this interval.
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // Keep the validated interval when a local search exceeds its budget.
            }
        }
        if (cursor == 0)
        {
            return points;
        }
        result.AddRange(samples.Skip(cursor).Where(sample => sample.Original).Select(sample => sample.Point));
        return result;
    }

    // Independently improve a terminal transition even if another part of the voyage is too
    // constrained for one end-to-end offshore search. Once clear of the harbour, leave the coast.
    internal IReadOnlyList<GeoPoint> ImproveTerminalTransition(IReadOnlyList<GeoPoint> points, CancellationToken token)
    {
        var samples = SampleRoute(points);
        var firstClear = samples.FindIndex(sample => geography.HasOffshoreClearance(sample.Point, sample.Point, token));
        if (firstClear < 2 || samples[firstClear].Distance <= ApproachTransitionKilometers ||
            !coastline.HasShortcutCoverage(points[0], samples[firstClear].Point))
        {
            return points;
        }
        var anchor = 0;
        // Preserve any genuine narrow strait leading out of the harbour before attempting open water.
        while (anchor + 1 < firstClear && geography.IsNarrowPassage(samples[anchor].Point, samples[anchor + 1].Point, token))
        {
            anchor++;
        }
        var start = samples[anchor].Point;
        var end = samples[firstClear].Point;
        var originalLength = samples[firstClear].Distance - samples[anchor].Distance;
        if (originalLength <= ApproachTransitionKilometers)
        {
            return points;
        }
        bool ClearOffshore(GeoPoint a, GeoPoint b, CancellationToken cancellationToken) =>
            geography.HasOffshoreClearance(a, b, cancellationToken) && coastline.CanUseExtendedShortcut(a, b);
        var exits = FindOffshoreExits(start, token);
        var finder = new CoastalPathFinder(ClearOffshore);
        foreach (var exit in exits.OrderBy(exit => GeographicDistance.Kilometers(start, exit) + GeographicDistance.Kilometers(exit, end)).Take(6))
        {
            // The local search is optional. Keep the caller's remaining budget for the other terminal.
            using var localBudget = CancellationTokenSource.CreateLinkedTokenSource(token);
            localBudget.CancelAfter(TimeSpan.FromMilliseconds(500));
            try
            {
                var offshore = find(finder, exit, end, localBudget.Token);
                GeoPoint[] candidate = [start, .. offshore];
                var candidateLength = GeographicDistance.NauticalMiles(candidate) * 1.852;
                if (candidateLength > originalLength * MaximumDistanceRatio || candidateLength - originalLength > MaximumExtraKilometers)
                {
                    continue;
                }
                var complete = samples.Take(anchor).Where(sample => sample.Original).Select(sample => sample.Point)
                    .Concat(candidate).Concat(samples.Skip(firstClear + 1).Where(sample => sample.Original).Select(sample => sample.Point)).ToArray();
                var originalReversals = LargeReversals(points);
                if (LargeReversals(complete).All(reversal => originalReversals.TryGetValue(reversal.Key, out var excess) && reversal.Value <= excess + 0.1))
                {
                    return complete;
                }
            }
            catch (MaritimeRouteUnavailableException)
            {
                // Continue with a different verified offshore exit.
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // The local search could not finish within its budget.
            }
        }
        return points;
    }

    internal List<GeoPoint> FindOffshoreExits(GeoPoint start, CancellationToken token)
    {
        var exits = new List<GeoPoint>();
        var centerScale = Math.Cos(start.Latitude * Math.PI / 180);
        if (centerScale < 0.15)
        {
            return exits;
        }
        const double kilometersPerDegree = Math.PI * GeographicDistance.EarthRadiusKilometers / 180;
        var clearance = StrictGeography.PreferredOffshoreClearanceKilometers;
        foreach (var radius in new[] { clearance, clearance * 1.25, ApproachTransitionKilometers })
        {
            for (var bearing = 0; bearing < 360; bearing += 15)
            {
                token.ThrowIfCancellationRequested();
                var angle = bearing * Math.PI / 180;
                var candidate = new GeoPoint(
                    start.Latitude + Math.Sin(angle) * radius / kilometersPerDegree,
                    Antimeridian.Normalize(start.Longitude + Math.Cos(angle) * radius / kilometersPerDegree / centerScale)
                );
                if (HasPreferredClearance(candidate, candidate, token) && PreservesTerminalClearance(start, candidate, token) &&
                    coastline.CanUseExtendedShortcut(start, candidate) &&
                    geography.CanTravel(start, candidate, token))
                {
                    exits.Add(candidate);
                }
            }
        }
        return exits;
    }

    // A short voyage between two ports may have no existing offshore vertices. Search a
    // checked connection between candidate exits when a straight offshore leg is unsuitable.
    internal IReadOnlyList<GeoPoint>? TryOffshoreConnection(
        GeoPoint start,
        GeoPoint end,
        double originalLength,
        CancellationToken token
    ) {
        var starts = FindOffshoreExits(start, token);
        var ends = FindOffshoreExits(end, token);
        var pairs = starts.SelectMany(a => ends.Select(b => (Start: a, End: b)))
            .OrderBy(
                pair => GeographicDistance.Kilometers(start, pair.Start) + GeographicDistance.Kilometers(pair.Start, pair.End) +
                    GeographicDistance.Kilometers(pair.End, end)
            );
        var finder = new CoastalPathFinder(
            (a, b, cancellationToken) => HasPreferredClearance(a, b, cancellationToken) && coastline.CanUseExtendedShortcut(a, b)
        );
        foreach (var pair in pairs.Take(6))
        {
            using var localBudget = CancellationTokenSource.CreateLinkedTokenSource(token);
            localBudget.CancelAfter(TimeSpan.FromMilliseconds(500));
            try
            {
                var offshore = find(finder, pair.Start, pair.End, localBudget.Token);
                GeoPoint[] candidate = [start, .. offshore, end];
                var length = GeographicDistance.NauticalMiles(candidate) * 1.852;
                // A short coastal voyage often has a necessary offshore departure and return.
                // Allow a larger relative increase only when its absolute detour is bounded.
                if (offshore.Count >= 2 && length <= originalLength * 2 &&
                    length - originalLength <= 4 * StrictGeography.PreferredOffshoreClearanceKilometers && !LargeReversals(candidate).Any())
                {
                    return candidate;
                }
            }
            catch (MaritimeRouteUnavailableException)
            {
                // Try another exit pair without changing the original route.
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // The individual checked offshore search exceeded its budget.
            }
        }
        return null;
    }

    internal IReadOnlyList<GeoPoint>? TryOffshoreLeg(
        GeoPoint start,
        GeoPoint end,
        double originalLength,
        Func<GeoPoint, GeoPoint, CancellationToken, bool> preferredEdge,
        CancellationToken token
    ) {
        var center = Interpolate(start, end, 0.5);
        var longitudeScale = Math.Cos(center.Latitude * Math.PI / 180);
        if (longitudeScale < 0.15)
        {
            return null;
        }
        var north = end.Latitude - start.Latitude;
        var east = Antimeridian.ShortestDelta(start.Longitude, end.Longitude) * longitudeScale;
        var separation = Math.Sqrt(north * north + east * east);
        const double kilometersPerDegree = Math.PI * GeographicDistance.EarthRadiusKilometers / 180;
        var clearance = StrictGeography.PreferredOffshoreClearanceKilometers;
        for (var distance = clearance / 2; distance <= clearance * 1.5; distance += clearance / 16)
        {
            token.ThrowIfCancellationRequested();
            foreach (var side in new[] { 1, -1 })
            {
                var offset = side * distance / kilometersPerDegree / separation;
                GeoPoint OffshorePoint(double fraction)
                {
                    var point = Interpolate(start, end, fraction);
                    return new GeoPoint(
                        point.Latitude + east * offset,
                        Antimeridian.Normalize(point.Longitude - north * offset / longitudeScale)
                    );
                }
                // Leave the middle of the voyage in the offshore zone. Two course changes allow
                // both port approaches to reach that zone within their normal transition radii.
                foreach (var fraction in new[] { 0.1, 0.15, 0.2, 0.25, 0.3, 0.35, 0.4 })
                {
                    var entry = OffshorePoint(fraction);
                    var exit = OffshorePoint(1 - fraction);
                    GeoPoint[] candidate = [start, entry, exit, end];
                    var candidateLength = GeographicDistance.NauticalMiles(candidate) * 1.852;
                    if (candidateLength <= originalLength * MaximumDistanceRatio &&
                        candidateLength - originalLength <= MaximumExtraKilometers &&
                        HasPreferredClearance(entry, exit, token) &&
                        PreservesTerminalClearance(start, entry, token) && PreservesTerminalClearance(end, exit, token) &&
                        (GeographicDistance.Kilometers(start, entry) <= ApproachTransitionKilometers + 2 || preferredEdge(start, entry, token)) &&
                        (GeographicDistance.Kilometers(exit, end) <= ApproachTransitionKilometers + 2 || preferredEdge(exit, end, token)) &&
                        candidate.Zip(candidate.Skip(1)).All(
                            edge => coastline.CanUseExtendedShortcut(edge.First, edge.Second) && geography.CanTravel(edge.First, edge.Second, token)
                        ))
                    {
                        return candidate;
                    }
                }
            }
        }
        return null;
    }

    internal static List<Sample> SampleRoute(IReadOnlyList<GeoPoint> points)
    {
        var samples = new List<Sample> { new(points[0], 0, true) };
        var distance = 0.0;
        for (var i = 1; i < points.Count; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            var length = GeographicDistance.Kilometers(a, b);
            var pieces = Math.Max(1, (int)Math.Ceiling(length / SampleKilometers));
            for (var part = 1; part <= pieces; part++)
            {
                var ratio = (double)part / pieces;
                samples.Add(new(part == pieces ? b : Interpolate(a, b, ratio), distance + length * ratio, part == pieces));
            }
            distance += length;
        }
        return samples;
    }

    private static GeoPoint Interpolate(GeoPoint start, GeoPoint end, double fraction) =>
        Antimeridian.Interpolate(start, end, fraction, normalizeLongitude: false);
}
