using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using System.Diagnostics;

namespace Passage.Routing.Coastal;

// Uses the worldwide indexed shoreline both to find and to validate local detours.
internal sealed class GlobalLandDetourRefiner(
    GlobalLandReference landReference,
    StrictGeography geography,
    Coastline? coastline = null,
    bool strict = false,
    Action<CancellationTokenSource, TimeSpan>? schedule = null,
    Action<RepairStage>? onStage = null
)
{
    private readonly Action<CancellationTokenSource, TimeSpan> scheduleBudget =
        schedule ?? ((source, delay) => source.CancelAfter(delay));
    internal GlobalLandReference SearchIndex { get; } = landReference.ForSearch(coastline, strict);
    private GlobalLandReference reference => SearchIndex;
    private const double TerminalTransitionKilometers = StrictGeography.PreferredOffshoreClearanceKilometers;
    private const double MaximumOpenSeaTransitionKilometers = 3 * StrictGeography.PreferredOffshoreClearanceKilometers;
    private const double MaximumDetourRatio = 1.5;
    private const double MaximumDetourExtraKilometers = 150;
    private const double PreferredWindowKilometers = 300;
    internal sealed record OffshoreExit(GeoPoint Anchor, IReadOnlyList<GeoPoint> Transition, double Length);

    private static void CommitRepair(List<GeoPoint> result, IReadOnlyList<GeoPoint> candidate,
        bool replaceStart, int endIndex, ref int index)
    {
        if (replaceStart) result.RemoveAt(result.Count - 1);
        for (var point = 1; point < candidate.Count; point++) result.Add(candidate[point]);
        index = endIndex;
    }

    private int ExpandBlockedSpan(
        IReadOnlyList<GeoPoint> points,
        int index,
        ref double length,
        IReadOnlySet<GeoPoint>? protectedPoints,
        IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks,
        IReadOnlyList<GeoPoint> terminalStops,
        CancellationToken token
    ) {
        var end = points[index];
        var endIndex = index;
        while (!reference.IsClear(end, end, 0, token) &&
            endIndex + 1 < points.Count &&
            protectedPoints?.Contains(end) != true &&
            !IsProtected(end, points[endIndex + 1], protectedLinks) &&
            !IsTerminalTransition(end, points[endIndex + 1], terminalStops))
        {
            length += GeographicDistance.Kilometers(end, points[endIndex + 1]);
            end = points[++endIndex];
            if (length > 80) break;
        }
        return endIndex;
    }

    internal IReadOnlyList<GeoPoint> Refine(
        IReadOnlyList<GeoPoint> points,
        IReadOnlyList<GeoPoint> terminalStops,
        IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks,
        CancellationToken token,
        IReadOnlySet<GeoPoint>? protectedPoints = null,
        TimeSpan? availableTime = null,
        TimeSpan? optionalTime = null
    ) {
        if (points.Count < 2)
        {
            return points;
        }
        if (IsReverse(points[0], points[^1]))
        {
            return Refine(points.Reverse().ToArray(), terminalStops, protectedLinks, token, protectedPoints, availableTime, optionalTime).Reverse().ToArray();
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        var workTime = availableTime ?? TimeSpan.FromSeconds(3);
        if (workTime <= TimeSpan.Zero) return points;
        var started = Stopwatch.GetTimestamp();
        scheduleBudget(budget, workTime);
        var result = new List<GeoPoint> { points[0] };
        var repaired = 0;
        var unresolved = 0;
        var index = 1;
        try
        {
            var route = points.ToList();
            // A directory reference is only needed when a separate water anchor can be
            // substituted. Saved edges cannot move and still undergo final chord validation.
            // A regional water check cannot certify a terminal that intersects the
            // active shoreline. Keep named pins as references and search from the pin.
            bool NeedsReference(GeoPoint point, GeoPoint adjacent) => !point.IsCoordinateEndpoint && !point.IsPortReference &&
                terminalStops.Contains(point) && !protectedLinks.Contains((point, adjacent)) && !protectedLinks.Contains((adjacent, point)) &&
                reference.Check(point, point, 0, budget.Token) == GlobalLandReference.SegmentStatus.LandIntersection;
            if (NeedsReference(route[0], route[1])) route.Insert(0, route[0] with { IsPortReference = true });
            if (NeedsReference(route[^1], route[^2])) route.Add(route[^1] with { IsPortReference = true });
            points = route;
            result[0] = points[0];
            var adjusted = points.ToArray();
            var anchors = protectedPoints?.ToHashSet() ?? new HashSet<GeoPoint>();
            for (var i = 1; i < adjusted.Length - 1; i++)
            {
                var point = adjusted[i];
                if (point.IsPortReference || point.IsCoordinateEndpoint || (protectedPoints?.Contains(point) == true && !adjusted[i - 1].IsPortReference && !adjusted[i + 1].IsPortReference) ||
                    protectedLinks.Contains((point, adjusted[i + 1])) || protectedLinks.Contains((adjusted[i + 1], point)) ||
                    protectedLinks.Contains((point, adjusted[i - 1])) || protectedLinks.Contains((adjusted[i - 1], point)) ||
                    reference.Check(point, point, 0, budget.Token) != GlobalLandReference.SegmentStatus.LandIntersection) continue;
                // Measure terminal displacement from the directory marker. Starting a second
                // search at an already displaced coastal snap can compound the offset.
                var marker = adjusted[i - 1].IsPortReference ? adjusted[i - 1] :
                    adjusted[i + 1].IsPortReference ? adjusted[i + 1] : point;
                if (GeographicDistance.Kilometers(marker, point) > CoastalRouteRefiner.MaximumImplicitPortAnchorKilometers) continue;
                var origin = marker;
                GeoPoint? partialAnchor = null;
                double[] radii = origin == point
                    ? [0.05, 0.1, 0.2, 0.3, 0.5, 0.75, 1.0, 1.5, 2.0, 3.0, 4.0, 5.0]
                    : [0.05, 0.1, 0.2, 0.3, 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 1.9, 2.0, 3.0, 4.0, 5.0];
                foreach (var radius in radii)
                {
                    var found = false;
                    for (var j = 0; j < 128; j++)
                    {
                        var angle = j * Math.PI / 64;
                        var next = new GeoPoint(
                            origin.Latitude + radius * Math.Sin(angle) / 111.2,
                            origin.Longitude + radius * Math.Cos(angle) / (111.2 * Math.Cos(origin.Latitude * Math.PI / 180))
                        );
                        if (GeographicDistance.Kilometers(marker, next) > CoastalRouteRefiner.MaximumImplicitPortAnchorKilometers ||
                            !reference.IsClear(next, next, 0, budget.Token) || coastline?.IsWater(next) == false ||
                            (strict && !StrictGeography.Shared.CanTravel(next, next, budget.Token))) continue;
                        bool Connects(GeoPoint other) => other.IsPortReference ||
                            (reference.IsClear(next, other, 0, budget.Token) &&
                                (!strict || StrictGeography.Shared.CanTravel(next, other, budget.Token)) &&
                                (coastline is null || coastline.CanTravel(other, next) && coastline.CanTravel(next, other) && coastline.PreservesMappedRestrictions(next, other)));
                        var before = Connects(adjusted[i - 1]);
                        var after = Connects(adjusted[i + 1]);
                        if ((before || after) && (before || GeographicDistance.Kilometers(next, adjusted[i - 1]) > 10) &&
                            (after || GeographicDistance.Kilometers(next, adjusted[i + 1]) > 10)) partialAnchor ??= next;
                        if (!before || !after) continue;
                        adjusted[i] = next;
                        found = true;
                        break;
                    }
                    if (found) break;
                }
                if (adjusted[i] == point && partialAnchor is not null) adjusted[i] = partialAnchor;
            }
            for (var i = 1; i < adjusted.Length - 1; i++)
            {
                if (points[i] == adjusted[i]) continue;
                anchors.Add(adjusted[i - 1]);
                anchors.Add(adjusted[i]);
                anchors.Add(adjusted[i + 1]);
            }
            protectedPoints = anchors;
            var connected = new List<GeoPoint> { adjusted[0] };
            for (var i = 1; i < adjusted.Length; i++)
            {
                var a = adjusted[i - 1];
                var b = adjusted[i];
                if ((a != points[i - 1] || b != points[i]) && !a.IsPortReference && !b.IsPortReference &&
                    !reference.IsClear(a, b, 0, budget.Token))
                {
                    var localFinder = new CoastalPathFinder((x, y, ct) => reference.IsClear(x, y, 0, ct) && (coastline is null || coastline.CanTravel(x, y) && coastline.PreservesMappedRestrictions(x, y)));
                    var localPath = localFinder.TryFindFineShortcut(a, b, GeographicDistance.Kilometers(a, b) * MaximumDetourRatio, budget.Token);
                    var span = GeographicDistance.Kilometers(a, b);
                    if (localPath is null && span > 80)
                    {
                        foreach (var offset in new[] { 5d, 10d, 20d, 40d })
                        {
                            var nearStart = a != points[i - 1];
                            var join = Interpolate(a, b, nearStart ? offset / span : 1 - offset / span);
                            if (!reference.IsClear(nearStart ? join : a, nearStart ? b : join, 0, budget.Token)) continue;
                            var section = localFinder.TryFindFineShortcut(nearStart ? a : join, nearStart ? join : b, offset * 2, budget.Token);
                            if (section is null) continue;
                            localPath = nearStart ? section.Append(b).ToArray() : section.Prepend(a).ToArray();
                            break;
                        }
                    }
                    if (localPath is not null)
                    {
                        foreach (var bend in localPath.Skip(1).SkipLast(1))
                        {
                            connected.Add(bend);
                            anchors.Add(bend);
                        }
                    }
                }
                connected.Add(b);
            }
            points = connected;
            for (; index < points.Count; index++)
            {
                budget.Token.ThrowIfCancellationRequested();
                var start = points[index - 1];
                var end = points[index];
                var length = GeographicDistance.Kilometers(start, end);

                if (IsProtected(start, end, protectedLinks) || IsTerminalTransition(start, end, terminalStops))
                {
                    result.Add(end);
                    continue;
                }

                var assessment = reference.Check(start, end, 0, budget.Token);
                if (assessment == GlobalLandReference.SegmentStatus.CoveredClear)
                {
                    result.Add(end);
                    continue;
                }

                if (assessment == GlobalLandReference.SegmentStatus.Unavailable)
                {
                    unresolved++;
                    result.Add(end);
                    continue;
                }

                var endIndex = ExpandBlockedSpan(points, index, ref length, protectedPoints, protectedLinks,
                    terminalStops, budget.Token);
                end = points[endIndex];

                // A 10 NM corridor can only join endpoints that already clear 10 NM. For a
                // land intersection, route a land-free detour and let section search improve it.
                var target = reference.IsClear(start, start, StrictGeography.PreferredOffshoreClearanceKilometers, budget.Token) &&
                    reference.IsClear(end, end, StrictGeography.PreferredOffshoreClearanceKilometers, budget.Token)
                        ? StrictGeography.PreferredOffshoreClearanceKilometers
                        : 0;
                IReadOnlyList<GeoPoint>? candidate = null;
                if (target == 0 && length > 0)
                {
                    // A shoal near one end of an archipelago reach can leave the
                    // midpoint in water while blocking the original edge. Check
                    // short lateral joins before starting the bounded coastal grid.
                    foreach (var fraction in new[] { .5, .125, .875, .25, .75 })
                    {
                        foreach (var offset in new[] { -0.5, 0.5, -1, 1, -2, 2, -4, 4, -8, 8, -12, 12, -18.52, 18.52 })
                        {
                            if (Math.Abs(offset) > length * .5) break;
                            var bend = OffshoreOffset(start, end, fraction, offset);
                            if (!reference.IsClear(start, bend, 0, budget.Token) ||
                                !reference.IsClear(bend, end, 0, budget.Token) ||
                                !geography.CanTravel(start, bend, budget.Token) ||
                                !geography.CanTravel(bend, end, budget.Token) ||
                                coastline is not null && (!coastline.CanTravel(start, bend) || !coastline.CanTravel(bend, end) ||
                                    !coastline.PreservesMappedRestrictions(start, bend) || !coastline.PreservesMappedRestrictions(bend, end)))
                                continue;
                            candidate = new[] { start, bend, end };
                            break;
                        }
                        if (candidate is not null) break;
                    }
                }
                // A land-clipped grid vertex in a skerry field need not force
                // an entire grid search. Rejoin on the next checked leg only if
                // no terminal, gate or charted turn is lost. The replacement
                // retains the established offshore clearance wherever applicable.
                if (candidate is null && length <= 30 && endIndex + 1 < points.Count &&
                    protectedPoints?.Contains(end) != true && !end.IsCoordinateEndpoint &&
                    !IsProtected(end, points[endIndex + 1], protectedLinks) &&
                    !IsTerminalTransition(end, points[endIndex + 1], terminalStops))
                {
                    var next = points[endIndex + 1];
                    var onward = GeographicDistance.Kilometers(end, next);
                    if (onward <= 30 && !next.IsPortReference &&
                        reference.IsClear(start, next, target, budget.Token) &&
                        geography.CanTravel(start, next, budget.Token) &&
                        (coastline is null || coastline.CanTravel(start, next) && coastline.PreservesMappedRestrictions(start, next)))
                    {
                        candidate = new[] { start, next };
                        length += onward;
                        end = next;
                        endIndex++;
                    }
                }
                candidate ??= FindDetour(start, end, target, budget.Token);
                var replaceStart = false;
                if (target == 0 && length <= 80 &&
                    (candidate is null || !IsAcceptable(candidate, length, target, budget.Token)))
                {
                    var finder = new CoastalPathFinder((a, b, cancellation) => reference.IsClear(a, b, 0, cancellation));
                    for (var attempt = 0; attempt < 3 && length <= 80; attempt++)
                    {
                        candidate = finder.TryFindFineShortcut(start, end, length * MaximumDetourRatio, budget.Token);
                        if (candidate is not null || endIndex + 1 >= points.Count ||
                            protectedPoints?.Contains(end) == true ||
                            IsProtected(end, points[endIndex + 1], protectedLinks) ||
                            IsTerminalTransition(end, points[endIndex + 1], terminalStops))
                        {
                            break;
                        }
                        length += GeographicDistance.Kilometers(end, points[endIndex + 1]);
                        end = points[++endIndex];
                    }
                    if (candidate is null && index >= 2 && result.Count >= 2 && result[^2] == points[index - 2] &&
                        protectedPoints?.Contains(start) != true && !IsProtected(result[^2], start, protectedLinks) &&
                        !IsTerminalTransition(result[^2], start, terminalStops))
                    {
                        length += GeographicDistance.Kilometers(result[^2], start);
                        candidate = finder.TryFindFineShortcut(result[^2], end, length * MaximumDetourRatio, budget.Token);
                        replaceStart = candidate is not null;
                    }
                }
                if (candidate is null || !IsAcceptable(candidate, length, target, budget.Token))
                {
                    OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance global-detour fallback=land-repair-unresolved spanKm={length:F2} vertices={endIndex - index + 2} targetKm={target:F2}");
                    unresolved++;
                    // Only consume the original edge when the expanded repair failed.
                    result.Add(points[index]);
                    continue;
                }

                CommitRepair(result, candidate, replaceStart, endIndex, ref index);
                repaired++;
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            unresolved++;
            result.AddRange(points.Skip(index));
        }

        // Corridor searches mutate the path in place and can stop between sections.
        // Retain the land repairs if that removes the last checked offshore run.
        var repairedRoute = result.ToArray();
        var deferredLocalSections = false;
        // All optional searches share the cutoff. Otherwise a timed-out crossing can
        // hand the time reserved for final straightening to the next coastal search.
        using var clearanceBudget = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
        var clearanceTime = (optionalTime ?? workTime) - Stopwatch.GetElapsedTime(started) - TimeSpan.FromMilliseconds(400);
        // Bound optional widening independently of mandatory land repairs.
        // Leave time for straightening and validation under a twenty-second caller deadline.
        const double longCrossingNauticalMiles = 3000;
        var longCrossing = GeographicDistance.NauticalMiles(result) > longCrossingNauticalMiles;
        var wideningTime = TimeSpan.FromSeconds(9) - Stopwatch.GetElapsedTime(started);
        if (clearanceTime > wideningTime) clearanceTime = wideningTime;
        if (clearanceTime <= TimeSpan.Zero) clearanceBudget.Cancel();
        else scheduleBudget(clearanceBudget, clearanceTime);
        if (!clearanceBudget.IsCancellationRequested)
        {
            try
            {
                // On ocean crossings, repair corridors spanning multiple grid windows before
                // optional searches spend the remaining budget on individual windows.
                if (longCrossing)
                {
                    ExtendOffshoreCorridors(result, terminalStops, protectedLinks, protectedPoints, clearanceBudget.Token);
                }
                result = ImproveClearanceSections(result, terminalStops, protectedLinks, protectedPoints, clearanceBudget.Token, ref repaired, out deferredLocalSections);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                unresolved++;
                OpenSeaClearanceDiagnostics.Trace("OpenSeaClearance global-detour fallback=global-clearance-budget");
            }
        }

        if (!clearanceBudget.IsCancellationRequested && result.Count > 3)
        {
            try
            {
                onStage?.Invoke(RepairStage.JoinedCorridor);
                ExtendOffshoreCorridors(result, terminalStops, protectedLinks, protectedPoints, clearanceBudget.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                unresolved++;
            }
        }

        // Fit local turns to the joined corridor, including unrelated sections on multi-stop voyages.
        if (deferredLocalSections && !clearanceBudget.IsCancellationRequested)
        {
            try
            {
                onStage?.Invoke(RepairStage.LocalClearance);
                result = ImproveClearanceSections(result, terminalStops, protectedLinks, protectedPoints, clearanceBudget.Token, ref repaired, out _, localOnly: true);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                unresolved++;
            }
        }

        if (coastline is not null && ClearanceRunAnalysis.FindClearanceRun(result, coastline, token) is null &&
            ClearanceRunAnalysis.FindClearanceRun(repairedRoute, coastline, token) is { } run)
        {
            result = repairedRoute.ToList();
            var anchors = protectedPoints?.ToHashSet() ?? [];
            for (var i = run.Start; i <= run.End; i++) anchors.Add(result[i]);
            protectedPoints = anchors;
        }
        if (!budget.IsCancellationRequested && result.Count > 2)
        {
            try
            {
                result = StraightenOpenWater(points, result, terminalStops, protectedLinks, protectedPoints, budget.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                OpenSeaClearanceDiagnostics.Trace("OpenSeaClearance global-detour fallback=straightening-budget");
            }
        }
        token.ThrowIfCancellationRequested();

        if (repaired > 0 || unresolved > 0)
        {
            OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance global-detour repairedSegments={repaired} unresolvedSegments={unresolved} budgetMs={workTime.TotalMilliseconds:F0}");
        }
        return result;
    }

    internal List<GeoPoint> StraightenOpenWater(
        IReadOnlyList<GeoPoint> original,
        List<GeoPoint> candidate,
        IReadOnlyList<GeoPoint> terminalStops,
        IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks,
        IReadOnlySet<GeoPoint>? protectedPoints,
        CancellationToken token
    ) {
        var keep = protectedPoints?.ToHashSet() ?? [];
        var previousNarrow = false;
        for (var i = 1; i < original.Count && !token.IsCancellationRequested; i++)
        {
            var a = original[i - 1];
            var b = original[i];
            var narrow = IsConstrained(a, b, token);
            if (IsProtected(a, b, protectedLinks) || IsTerminalTransition(a, b, terminalStops))
            {
                keep.Add(a);
                keep.Add(b);
            }
            // Retain the center of a continuous constrained reach. A single narrow
            // cross-section near an island does not make that detour mandatory.
            if (previousNarrow && narrow) keep.Add(a);
            previousNarrow = narrow;
        }
        var shortened = new List<GeoPoint> { candidate[0] };
        var index = 0;
        try
        {
            while (index < candidate.Count - 1)
            {
                token.ThrowIfCancellationRequested();
                var limit = Math.Min(index + 14, candidate.Count - 1);
                var distances = new double[limit - index + 1];
                for (var j = index + 1; j <= limit; j++)
                {
                    distances[j - index] = distances[j - index - 1] +
                        GeographicDistance.Kilometers(candidate[j - 1], candidate[j]);
                    if (!keep.Contains(candidate[j])) continue;
                    limit = j;
                    break;
                }
                var next = index + 1;
                IReadOnlyList<GeoPoint>? replacement = null;
                for (var j = limit; j > next; j--)
                {
                    var clearance = StrictGeography.PreferredOffshoreClearanceKilometers;
                    var directDistance = GeographicDistance.Kilometers(candidate[index], candidate[j]);
                    var saving = distances[j - index] - directDistance;
                    if (saving < 1) continue;
                    if (reference.IsClear(candidate[index], candidate[j], clearance, token))
                    {
                        next = j;
                        break;
                    }
                    if (saving < clearance || !reference.IsClear(candidate[index], candidate[index], clearance, token) ||
                        !reference.IsClear(candidate[j], candidate[j], clearance, token)) continue;
                    var detour = TryStraightOffshorePath(candidate[index], candidate[j], directDistance, clearance, token);
                    if (detour is null || GeographicDistance.NauticalMiles(detour) * 1.852 + 1 >= distances[j - index]) continue;
                    next = j;
                    replacement = detour;
                    break;
                }
                if (replacement is null) shortened.Add(candidate[next]);
                else shortened.AddRange(replacement.Skip(1));
                index = next;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            shortened.AddRange(candidate.Skip(index + 1));
        }
        if (!token.IsCancellationRequested) SmoothTransitions(shortened, keep, token);
        return shortened;
    }

    internal void SmoothTransitions(List<GeoPoint> route, IReadOnlySet<GeoPoint> keep, CancellationToken token)
    {
        var target = StrictGeography.PreferredOffshoreClearanceKilometers;
        for (var i = 1; i < route.Count - 1; i++)
        {
            token.ThrowIfCancellationRequested();
            var a = route[i - 1];
            var b = route[i];
            var c = route[i + 1];
            if (keep.Contains(b) || a.IsPortReference || c.IsPortReference) continue;
            var firstLength = GeographicDistance.Kilometers(a, b);
            var secondLength = GeographicDistance.Kilometers(b, c);
            var direct = GeographicDistance.Kilometers(a, c);
            if (firstLength + secondLength - direct < 3 || direct * direct >= firstLength * firstLength + secondLength * secondLength) continue;

            double ExistingFloor(GeoPoint start, GeoPoint end)
            {
                foreach (var floor in new[] { target, target / 2, target / 5, target / 10, target / 20 })
                {
                    if (reference.IsClear(start, end, floor, token)) return floor;
                }
                return 0;
            }
            var firstFloor = ExistingFloor(a, b);
            var secondFloor = ExistingFloor(b, c);
            foreach (var fraction in new[] { 0.5, 0.3, 0.15 })
            {
                // Trim both sides of an avoidable hook without forcing the route onto the
                // clearance boundary. Validate each complete replacement before keeping it.
                var trim = Math.Min(firstLength, secondLength) * fraction;
                var before = Interpolate(b, a, trim / firstLength);
                var after = Interpolate(b, c, trim / secondLength);
                var bridge = GeographicDistance.Kilometers(before, after);
                if (trim * 2 - bridge < 0.5 || !reference.IsClear(before, after, Math.Min(firstFloor, secondFloor), token)) continue;
                if (!reference.IsClear(a, before, firstFloor, token) || !reference.IsClear(after, c, secondFloor, token)) continue;
                if (Math.Max(firstFloor, secondFloor) >= target &&
                    !reference.IsClear(before, after, target, token))
                {
                    if (firstFloor == secondFloor) continue;
                    var inside = firstFloor < target ? a : c;
                    var outer = firstFloor < target ? after : before;
                    var inner = firstFloor < target ? before : after;
                    if (!PreservesOffshoreTransition(b, outer, inner, inside, target, token)) continue;
                }
                route[i] = before;
                route.Insert(++i, after);
                break;
            }
        }
    }

    internal bool PreservesOffshoreTransition(
        GeoPoint oldTurn,
        GeoPoint offshore,
        GeoPoint approach,
        GeoPoint inshore,
        double target,
        CancellationToken token
    ) {
        var oldLength = GeographicDistance.Kilometers(oldTurn, inshore);
        if (oldLength > MaximumOpenSeaTransitionKilometers || !reference.IsClear(offshore, approach, target / 2, token)) return false;
        double DistanceBeforeFirstShortfall(GeoPoint start, GeoPoint end, double distance)
        {
            var low = 0d;
            var high = 1d;
            for (var step = 0; step < 7; step++)
            {
                var mid = (low + high) / 2;
                if (reference.IsClear(start, Interpolate(start, end, mid), target, token)) low = mid;
                else high = mid;
            }
            return low * distance;
        }
        var oldClear = DistanceBeforeFirstShortfall(oldTurn, inshore, oldLength);
        var bridge = GeographicDistance.Kilometers(offshore, approach);
        var newClear = DistanceBeforeFirstShortfall(offshore, approach, bridge);
        var newLength = bridge + GeographicDistance.Kilometers(approach, inshore);
        // The checked offshore leg may join the final channel transition earlier only
        // when the total length inside the clearance band also gets shorter.
        return newLength - newClear <= oldLength - oldClear - oldLength / 128;
    }

    // Search beyond temporary grid boundaries when islands pin a long stretch to the coast.
    // Every replacement reconnects at existing clear water or a checked harbour exit.
    internal void ExtendOffshoreCorridors(
        List<GeoPoint> route,
        IReadOnlyList<GeoPoint> terminals,
        IReadOnlySet<(GeoPoint, GeoPoint)> links,
        IReadOnlySet<GeoPoint>? required,
        CancellationToken token
    ) {
        var target = StrictGeography.PreferredOffshoreClearanceKilometers;
        var first = 0;
        for (var i = 1; i < route.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var a = route[i - 1];
            var b = route[i];
            if (IsProtected(a, b, links) || IsTerminalTransition(a, b, terminals))
            {
                first = i;
                continue;
            }
            var blockedNext = i == route.Count - 1 || IsProtected(b, route[i + 1], links) ||
                IsTerminalTransition(b, route[i + 1], terminals);
            var clear = reference.IsClear(b, b, target, token);
            if (!clear && required?.Contains(b) != true && !blockedNext) continue;
            if (i - first >= 2 && GeographicDistance.Kilometers(route[first], b) >= 3 * target)
            {
                var section = route.GetRange(first, i - first + 1);
                var reverse = !clear;
                if (reverse) section.Reverse();
                var arc = TryOuterArc(section, target, token);
                // Short coastal windows can pin both ends against the same headland.
                // Rejoin farther along checked open water so the detour is judged over
                // the full approach, without moving mandatory stops or channel guides.
                if (arc is null && clear && reference.IsClear(route[first], route[first], target, token))
                {
                    int Extend(int index, int direction)
                    {
                        var length = 0d;
                        while (length < PreferredWindowKilometers / 2 && required?.Contains(route[index]) != true)
                        {
                            var next = index + direction;
                            if (next < 0 || next >= route.Count || IsProtected(route[index], route[next], links) ||
                                IsTerminalTransition(route[index], route[next], terminals) ||
                                !reference.IsClear(route[index], route[next], target, token)) break;
                            var leg = GeographicDistance.Kilometers(route[index], route[next]);
                            if (length + leg > PreferredWindowKilometers) break;
                            length += leg;
                            index = next;
                        }
                        return index;
                    }
                    var left = Extend(first, -1);
                    var right = Extend(i, 1);
                    if (left < first || right > i)
                    {
                        var detour = FindDetour(route[left], route[right], target, token, expanded: true);
                        var old = route.GetRange(left, right - left + 1);
                        if (detour is not null && IsAcceptable(detour, GeographicDistance.NauticalMiles(old) * 1.852, target, token))
                        {
                            first = left;
                            i = right;
                            arc = detour.ToList();
                        }
                    }
                }
                if (arc is not null)
                {
                    if (reverse) arc.Reverse();
                    route.RemoveRange(first, i - first + 1);
                    route.InsertRange(first, arc);
                    i = first + arc.Count - 1;
                }
            }
            first = i;
        }
    }

    internal List<GeoPoint>? TryOuterArc(List<GeoPoint> section, double target, CancellationToken token)
    {
        var end = section[^1];
        if (!reference.IsClear(end, end, target, token)) return null;
        var oldLength = GeographicDistance.NauticalMiles(section) * 1.852;
        bool FitsSearchBound(IReadOnlyList<GeoPoint> path)
        {
            var length = GeographicDistance.NauticalMiles(path) * 1.852;
            return length <= oldLength * MaximumDetourRatio && length - oldLength <= MaximumDetourExtraKilometers;
        }
        var prefix = 0d;
        for (var i = 0; i < section.Count - 1; i++)
        {
            var start = section[i];
            if (i > 0)
            {
                prefix += GeographicDistance.Kilometers(section[i - 1], start);
                if (prefix >= 2 * MaximumOpenSeaTransitionKilometers || !reference.IsClear(section[i - 1], start, 0, token)) break;
            }
            if (reference.IsClear(start, start, target, token))
            {
                var direct = TryStraightOffshorePath(start, end, GeographicDistance.Kilometers(start, end), target, token);
                if (direct is not null)
                {
                    List<GeoPoint> checkedRoute = [.. section.Take(i), .. direct];
                    if (FitsSearchBound(checkedRoute)) return checkedRoute;
                }
                var safeExits = FindOffshoreExits(start, section[i + 1], end, token, searchIndirect: false);
                foreach (var anchor in safeExits.Where(exit => exit.Length > 0))
                {
                    var path = TryStraightOffshorePath(anchor.Anchor, end, GeographicDistance.Kilometers(anchor.Anchor, end), target, token);
                    if (path is null) continue;
                    List<GeoPoint> through = [.. section.Take(i), .. anchor.Transition, .. path.Skip(1)];
                    if (FitsSearchBound(through)) return through;
                }
                break;
            }
            // Follow a checked harbour bend until a direct exit to open water is visible.
            if (prefix < MaximumOpenSeaTransitionKilometers)
            {
                var exits = FindOffshoreExits(start, section[i + 1], end, token, searchIndirect: false);
                foreach (var exit in exits.OrderBy(e => e.Length + GeographicDistance.Kilometers(e.Anchor, end)))
                {
                    if (prefix + exit.Length > MaximumOpenSeaTransitionKilometers) continue;
                    var bridge = TryStraightOffshorePath(exit.Anchor, end, GeographicDistance.Kilometers(exit.Anchor, end), target, token);
                    if (bridge is null) continue;
                    List<GeoPoint> joined = [.. section.Take(i), .. exit.Transition, .. bridge.Skip(1)];
                    if (FitsSearchBound(joined)) return joined;
                }
            }
            // Project the outgoing course past the island fringe before turning. Check
            // the short transition independently of every subsequent offshore chord.
            var course = GeographicDistance.Kilometers(start, section[i + 1]);
            if (course == 0 || course + prefix < MaximumOpenSeaTransitionKilometers / 2) continue;
            foreach (var steps in new[] { 3, 2, 1 })
            {
                var exit = Interpolate(start, section[i + 1], steps * target * 0.99 / course);
                if (!reference.IsClear(exit, exit, target, token) || !reference.IsClear(start, exit, 0, token)) continue;
                foreach (var extension in new[] { 6, 5, 4 })
                {
                    var outer = Interpolate(start, section[i + 1], extension * target / course);
                    if (!reference.IsClear(exit, outer, target, token)) continue;
                    var beyond = TryStraightOffshorePath(outer, end, GeographicDistance.Kilometers(outer, end), target, token, wider: true);
                    if (beyond is null) continue;
                    List<GeoPoint> wide = [.. section.Take(i + 1), exit, .. beyond];
                    if (FitsSearchBound(wide)) return wide;
                }
                break;
            }
        }
        return null;
    }

    private static GeoPoint[] CopySection(IReadOnlyList<GeoPoint> points, int first, int last)
    {
        var section = new GeoPoint[last - first + 1];
        for (var i = 0; i < section.Length; i++) section[i] = points[first + i];
        return section;
    }

    internal List<GeoPoint> ImproveClearanceSections(
        IReadOnlyList<GeoPoint> points,
        IReadOnlyList<GeoPoint> terminalStops,
        IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks,
        IReadOnlySet<GeoPoint>? protectedPoints,
        CancellationToken token,
        ref int repaired,
        out bool deferredLocalSections,
        bool localOnly = false
    ) {
        deferredLocalSections = false;
        var sections = new List<(int Start, int End, double Length)>();
        var length = 0d;
        var sectionStart = 0;
        var departureStart = -1;
        var departureLength = 0d;
        void AddSection(int end)
        {
            if (end > sectionStart) sections.Add((sectionStart, end, length));
            sectionStart = end;
            length = 0;
        }
        for (var index = 1; index < points.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var start = points[index - 1];
            var end = points[index];
            var edgeLength = GeographicDistance.Kilometers(start, end);
            var fixedLink = IsProtected(start, end, protectedLinks) || IsTerminalTransition(start, end, terminalStops);
            if (fixedLink || IsConstrained(start, end, token))
            {
                // Enter an inferred channel at its first checked center point. Holding the
                // preceding turn fixed can force an exposed chord to hug a headland.
                var canAdjustEntry = !fixedLink && sectionStart < index - 1 &&
                    protectedPoints?.Contains(start) != true && edgeLength <= TerminalTransitionKilometers;
                if (canAdjustEntry) length += edgeLength;
                AddSection(canAdjustEntry ? index : index - 1);
                sectionStart = index;
                if (!fixedLink && !canAdjustEntry && protectedPoints?.Contains(start) != true &&
                    (protectedPoints?.Contains(end) != true) && edgeLength <= TerminalTransitionKilometers)
                {
                    if (departureStart < 0 || departureLength + edgeLength > TerminalTransitionKilometers)
                    {
                        departureStart = index - 1;
                        departureLength = 0;
                    }
                    departureLength += edgeLength;
                }
                else
                {
                    departureStart = -1;
                    departureLength = 0;
                }
                continue;
            }
            if (departureStart >= 0)
            {
                sectionStart = departureStart;
                length += departureLength;
                departureStart = -1;
                departureLength = 0;
            }
            length += edgeLength;
            if (protectedPoints?.Contains(points[index]) == true) AddSection(index);
        }
        AddSection(points.Count - 1);

        var replacements = new Dictionary<int, (int End, IReadOnlyList<GeoPoint> Points)>();
        var windows = sections.SelectMany(section => SplitForSearch(points, section.Start, section.End, section.Length));
        var ordered = windows.OrderByDescending(section => section.Length).ToArray();
        var hasCrossing = ordered.Any(section => section.Length > PreferredWindowKilometers);
        foreach (var section in ordered)
        {
            if (token.IsCancellationRequested) break;
            if (localOnly && section.Length > PreferredWindowKilometers) continue;
            if (!localOnly && hasCrossing && section.Length <= PreferredWindowKilometers)
            {
                deferredLocalSections = true;
                break;
            }
            // Share the voyage deadline. A long section may need most of the search time.
            var replacement = ImproveClearanceSection(CopySection(points, section.Start, section.End), token);
            if (replacement is not null)
            {
                replacements.Add(section.Start, (section.End, replacement));
                repaired++;
            }
        }
        var result = new List<GeoPoint> { points[0] };
        for (var index = 0; index < points.Count - 1;)
        {
            if (replacements.TryGetValue(index, out var replacement))
            {
                result.AddRange(replacement.Points.Skip(1));
                index = replacement.End;
                continue;
            }
            result.Add(points[++index]);
        }
        return result;
    }

    internal bool IsConstrained(GeoPoint start, GeoPoint end, CancellationToken token)
    {
        if (!geography.IsNarrowPassage(start, end, token)) return false;
        var center = Interpolate(start, end, 0.5);
        var scale = Math.Cos(center.Latitude * Math.PI / 180);
        var east = Antimeridian.ShortestDelta(start.Longitude, end.Longitude) * scale;
        var north = end.Latitude - start.Latitude;
        var span = Math.Sqrt(east * east + north * north);
        if (span == 0 || scale <= 0) return true;
        var radius = StrictGeography.PreferredOffshoreClearanceKilometers / 110.5;
        GeoPoint BankProbe(double sign) => new(
            center.Latitude + sign * radius * east / span,
            Antimeridian.Normalize(center.Longitude - sign * radius * north / (span * scale))
        );
        // A regional cross-section can look narrow even when the detailed shoreline has
        // open water on one side. Keep the centerline when both banks constrain that reach.
        return !reference.IsClear(center, BankProbe(-1), 0, token) &&
            !reference.IsClear(center, BankProbe(1), 0, token);
    }

    private static IEnumerable<(int Start, int End, double Length)> SplitForSearch(
        IReadOnlyList<GeoPoint> points,
        int start,
        int end,
        double sectionLength
    ) {
        var count = Math.Max(1, (int)Math.Round(sectionLength / PreferredWindowKilometers));
        var preferredLength = sectionLength / count;
        var length = 0d;
        var windowStart = start;
        for (var index = start + 1; index <= end; index++)
        {
            length += GeographicDistance.Kilometers(points[index - 1], points[index]);
            if (index != end && (length < preferredLength || sectionLength - length < preferredLength / 2)) continue;
            yield return (windowStart, index, length);
            sectionLength -= length;
            windowStart = index;
            length = 0;
        }
    }

    internal IReadOnlyList<GeoPoint>? ImproveClearanceSection(IReadOnlyList<GeoPoint> section, CancellationToken token)
    {
        if (section.Count < 2)
        {
            return null;
        }
        if (IsReverse(section[0], section[^1]))
        {
            var canonical = ImproveClearanceSection(section.Reverse().ToArray(), token);
            return canonical?.Reverse().ToArray();
        }
        var samples = Sample(section, 20);
        var safe = new List<int>();
        for (var index = 0; index < samples.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            if (reference.Check(samples[index].Point, samples[index].Point, StrictGeography.PreferredOffshoreClearanceKilometers, token) ==
                GlobalLandReference.SegmentStatus.CoveredClear)
            {
                safe.Add(index);
            }
        }
        if (safe.Count < 2)
        {
            return TryWholeSectionDetour(section, token);
        }

        var first = safe[0];
        var last = safe[^1];
        var firstDistance = samples[first].Distance;
        var lastDistance = samples[last].Distance;
        var originalLength = samples[^1].Distance;
        var transitionAtStart = firstDistance;
        var transitionAtEnd = originalLength - lastDistance;
        if (last <= first || lastDistance - firstDistance < 4 * StrictGeography.PreferredOffshoreClearanceKilometers ||
            transitionAtStart > MaximumOpenSeaTransitionKilometers || transitionAtEnd > MaximumOpenSeaTransitionKilometers)
        {
            return TryWholeSectionDetour(section, token);
        }
        var anchorStart = samples[first].Point;
        var anchorEnd = samples[last].Point;
        var clearance = StrictGeography.PreferredOffshoreClearanceKilometers;
        if (reference.IsClear(anchorStart, anchorEnd, clearance, token) &&
            GeographicDistance.Kilometers(anchorStart, anchorEnd) + 0.1 < lastDistance - firstDistance)
        {
            var direct = JoinOffshoreRoute(samples, first, last, [anchorStart, anchorEnd]);
            if (IsAcceptable(direct, originalLength, 0, token)) return direct;
        }
        if (samples.Skip(first).Take(last - first).Zip(samples.Skip(first + 1).Take(last - first))
            .All(edge => reference.IsClear(edge.First.Point, edge.Second.Point, clearance, token)))
        {
            return null;
        }

        // A single checked bend avoids a grid search on long coastal crossings.
        if (originalLength > PreferredWindowKilometers)
        {
            foreach (var fraction in new[] { 0.5, 0.4, 0.6 })
            {
                foreach (var factor in new[] { -4, 4, -3, 3, -5, 5 })
                {
                    var bend = OffshoreOffset(anchorStart, anchorEnd, fraction, factor * clearance);
                    if (!reference.IsClear(anchorStart, bend, clearance, token) ||
                        !reference.IsClear(bend, anchorEnd, clearance, token)) continue;
                    var bypass = JoinOffshoreRoute(samples, first, last, [anchorStart, bend, anchorEnd]);
                    if (IsAcceptable(bypass, originalLength, 0, token)) return bypass;
                }
            }
        }
        var offshore = FindDetour(anchorStart, anchorEnd, clearance, token);
        if (offshore is null)
        {
            return TryWholeSectionDetour(section, token);
        }
        var candidate = JoinOffshoreRoute(samples, first, last, offshore);
        if (!IsAcceptable(candidate, originalLength, 0, token) ||
            !offshore.Zip(offshore.Skip(1)).All(edge => reference.IsClear(edge.First, edge.Second, clearance, token)))
        {
            return TryWholeSectionDetour(section, token);
        }
        return candidate;
    }

    private static GeoPoint[] JoinOffshoreRoute(
        IReadOnlyList<(GeoPoint Point, double Distance, bool Original)> samples,
        int first,
        int last,
        IReadOnlyList<GeoPoint> offshore
    ) => [
        .. samples.Take(first).Where(sample => sample.Original).Select(sample => sample.Point),
        .. offshore,
        .. samples.Skip(last + 1).Where(sample => sample.Original).Select(sample => sample.Point)
    ];

    internal IReadOnlyList<GeoPoint>? TryWholeSectionDetour(IReadOnlyList<GeoPoint> section, CancellationToken token)
    {
        var starts = FindSectionExits(section, token);
        // A detour requires two exits. Save the remaining search budget for other
        // sections when the first shore has no checked connection to open water.
        if (starts.Count == 0)
        {
            OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance global-detour fallback=no-offshore-exits start={section[0].Latitude:F4},{section[0].Longitude:F4} end={section[^1].Latitude:F4},{section[^1].Longitude:F4} startExits=0 endExits=unchecked");
            return null;
        }
        var ends = FindSectionExits(section.Reverse().ToArray(), token);
        if (ends.Count == 0)
        {
            OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance global-detour fallback=no-offshore-exits start={section[0].Latitude:F4},{section[0].Longitude:F4} end={section[^1].Latitude:F4},{section[^1].Longitude:F4} startExits={starts.Count} endExits={ends.Count}");
            return null;
        }

        onStage?.Invoke(RepairStage.RankExits);
        var pairs = (
            from start in starts
            from end in ends
            select new
            {
                Start = start,
                End = end,
                Interior = GeographicDistance.Kilometers(start.Anchor, end.Anchor),
                Transitions = start.Length + end.Length,
                Turns = JoinTurnCost(start, end.Anchor) + JoinTurnCost(end, start.Anchor)
            }
        )
            .OrderBy(pair => pair.Interior + 2 * pair.Transitions + 2 * pair.Turns)
            .ThenBy(pair => pair.Start.Anchor.Latitude)
            .ThenBy(pair => pair.Start.Anchor.Longitude)
            .ThenBy(pair => pair.End.Anchor.Latitude)
            .ThenBy(pair => pair.End.Anchor.Longitude)
            .Take(8)
            .ToArray();
        var originalLength = section.Zip(section.Skip(1)).Sum(edge => GeographicDistance.Kilometers(edge.First, edge.Second));
        var attempts = 0;
        foreach (var pair in pairs)
        {
            token.ThrowIfCancellationRequested();
            if (pair.Interior + pair.Transitions > Math.Min(originalLength * MaximumDetourRatio, originalLength + MaximumDetourExtraKilometers)) continue;
            if (pair.Turns > StrictGeography.PreferredOffshoreClearanceKilometers / 2) continue;
            if (!reference.IsClear(pair.Start.Anchor, pair.End.Anchor, StrictGeography.PreferredOffshoreClearanceKilometers, token)) continue;
            return JoinExits(pair.Start, pair.End, [pair.Start.Anchor, pair.End.Anchor]);
        }
        var detour = TryIndirectExits(pairs.Take(2).Select(pair => (pair.Start, pair.End)), originalLength, token, ref attempts);
        if (detour is not null) return detour;
        OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance global-detour fallback=no-safe-corridor start={section[0].Latitude:F4},{section[0].Longitude:F4} end={section[^1].Latitude:F4},{section[^1].Longitude:F4} startExits={starts.Count} endExits={ends.Count} attempts={attempts}");
        return null;
    }

    internal IReadOnlyList<GeoPoint>? TryIndirectExits(
        IEnumerable<(OffshoreExit Start, OffshoreExit End)> shortlisted,
        double originalLength, CancellationToken token, ref int attempts
    ) {
        foreach (var pair in shortlisted)
        {
            token.ThrowIfCancellationRequested();
            attempts++;
            var offshore = FindDetour(pair.Start.Anchor, pair.End.Anchor, StrictGeography.PreferredOffshoreClearanceKilometers, token);
            if (offshore is null || !offshore.Zip(offshore.Skip(1)).All(
                    edge => reference.IsClear(edge.First, edge.Second, StrictGeography.PreferredOffshoreClearanceKilometers, token)
                ))
            {
                continue;
            }
            if (offshore.Count > 1 && JoinTurnCost(pair.Start, offshore[1]) + JoinTurnCost(pair.End, offshore[^2]) >
                StrictGeography.PreferredOffshoreClearanceKilometers / 2) continue;
            var candidate = JoinExits(pair.Start, pair.End, offshore);
            var candidateLength = candidate.Zip(candidate.Skip(1)).Sum(edge => GeographicDistance.Kilometers(edge.First, edge.Second));
            if (candidateLength > originalLength * MaximumDetourRatio ||
                candidateLength - originalLength > MaximumDetourExtraKilometers)
            {
                continue;
            }
            return candidate;
        }
        return null;
    }

    private static GeoPoint[] JoinExits(OffshoreExit start, OffshoreExit end, IReadOnlyList<GeoPoint> offshore)
    {
        GeoPoint[] points = [.. start.Transition, .. offshore.Skip(1), .. end.Transition.Reverse().Skip(1)];
        return points.Where((point, index) => index == 0 || points[index - 1] != point).ToArray();
    }

    private static double JoinTurnCost(OffshoreExit exit, GeoPoint offshore)
    {
        if (exit.Transition.Count < 2) return 0;
        var previous = exit.Transition[^2];
        var anchor = exit.Anchor;
        var approachLength = GeographicDistance.Kilometers(previous, anchor);
        var offshoreLength = GeographicDistance.Kilometers(anchor, offshore);
        if (approachLength == 0 || offshoreLength == 0) return 0;
        // Compare equal near-junction lengths so a long offshore leg does not amplify the turn.
        var length = Math.Min(approachLength, Math.Min(offshoreLength, StrictGeography.PreferredOffshoreClearanceKilometers / 2));
        var before = Interpolate(anchor, previous, length / approachLength);
        var after = Interpolate(anchor, offshore, length / offshoreLength);
        return Math.Max(0, 2 * length - GeographicDistance.Kilometers(before, after));
    }

    private List<OffshoreExit> FindSectionExits(IReadOnlyList<GeoPoint> section, CancellationToken token)
    {
        var direct = FindOffshoreExits(section[0], section[1], section[^1], token);
        if (direct.Count >= 2) return direct;

        // Follow the existing checked reach to an exit when a bend hides open water from
        // the end of the section. Keep the entire prefix and cap the transition length.
        var length = 0d;
        for (var i = 1; i < Math.Min(section.Count - 1, 4); i++)
        {
            var previous = section[i - 1];
            var point = section[i];
            length += GeographicDistance.Kilometers(previous, point);
            if (length >= MaximumOpenSeaTransitionKilometers ||
                !reference.IsClear(previous, point, 0, token)) break;
            if (length < 4 && i < section.Count - 2) continue;
            foreach (var exit in FindOffshoreExits(point, section[i + 1], section[^1], token, searchIndirect: false))
            {
                if (length + exit.Length > MaximumOpenSeaTransitionKilometers) continue;
                direct.Add(new(exit.Anchor, [.. section.Take(i), .. exit.Transition], length + exit.Length));
            }
            if (direct.Count >= 2) break;
        }
        return direct;
    }

    internal List<OffshoreExit> FindOffshoreExits(
        GeoPoint origin,
        GeoPoint coursePoint,
        GeoPoint destination,
        CancellationToken token,
        bool searchIndirect = true
    ) {
        var result = new List<OffshoreExit>();
        var indirect = new List<GeoPoint>();
        var preferred = StrictGeography.PreferredOffshoreClearanceKilometers;
        var transitionClearance = new[] { preferred, preferred / 5, preferred / 10, preferred / 20 }.FirstOrDefault(
            clearance => reference.IsClear(origin, origin, clearance, token)
        );
        if (transitionClearance == preferred)
        {
            result.Add(new(origin, [origin], 0));
        }
        var scale = Math.Cos(origin.Latitude * Math.PI / 180);
        if (scale < 0.15)
        {
            return result;
        }
        foreach (var candidate in ExitCandidates(origin, coursePoint, token))
        {
            if (!reference.IsClear(candidate, candidate, StrictGeography.PreferredOffshoreClearanceKilometers, token)) continue;
            if (reference.IsClear(origin, candidate, transitionClearance, token))
            {
                result.Add(new(candidate, [origin, candidate], GeographicDistance.Kilometers(origin, candidate)));
            }
            else indirect.Add(candidate);
        }
        if (searchIndirect && result.Count <= 1 && indirect.Count > 0)
        {
            // A bend in the approach can hide a viable exit from direct line of sight.
            var limit = MaximumOpenSeaTransitionKilometers;
            var finder = new CoastalPathFinder((a, b, cancellation) => reference.IsClear(a, b, transitionClearance, cancellation));
            var anchors = indirect.OrderBy(
                point => 2 * GeographicDistance.Kilometers(origin, point) + GeographicDistance.Kilometers(point, destination)
            ).Take(2);
            foreach (var anchor in anchors)
            {
                if (GeographicDistance.Kilometers(origin, anchor) >= limit) continue;
                var transition = finder.TryFindFineShortcut(origin, anchor, limit, token);
                if (transition is null) continue;
                result.Add(new(anchor, transition, GeographicDistance.NauticalMiles(transition) * 1.852));
                break;
            }
        }
        return result;
    }

    internal static IEnumerable<GeoPoint> ExitCandidates(GeoPoint origin, GeoPoint coursePoint, CancellationToken token)
    {
        var scale = Math.Cos(origin.Latitude * Math.PI / 180);
        const double kilometersPerDegree = Math.PI * GeographicDistance.EarthRadiusKilometers / 180;
        var course = Math.Atan2(
            coursePoint.Latitude - origin.Latitude,
            Antimeridian.ShortestDelta(origin.Longitude, coursePoint.Longitude) * scale
        );
        var bearings = new double[] { 0, -15, 15, -30, 30 }.Select(offset => course + offset * Math.PI / 180)
            .Concat(Enumerable.Range(0, 8).Select(index => index * Math.PI / 4));
        foreach (var radius in new[]
            {
                StrictGeography.PreferredOffshoreClearanceKilometers,
                28,
                MaximumOpenSeaTransitionKilometers
            })
        {
            foreach (var angle in bearings)
            {
                token.ThrowIfCancellationRequested();
                yield return new GeoPoint(
                    origin.Latitude + Math.Sin(angle) * radius / kilometersPerDegree,
                    Antimeridian.Normalize(origin.Longitude + Math.Cos(angle) * radius / kilometersPerDegree / scale)
                );
            }
        }
    }

    internal static bool IsReverse(GeoPoint start, GeoPoint end) => start.Latitude > end.Latitude ||
        (start.Latitude == end.Latitude && start.Longitude > end.Longitude);

    private static List<(GeoPoint Point, double Distance, bool Original)> Sample(IReadOnlyList<GeoPoint> points, double spacingKilometers)
    {
        var result = new List<(GeoPoint, double, bool)> { (points[0], 0, true) };
        var distance = 0.0;
        for (var index = 1; index < points.Count; index++)
        {
            var start = points[index - 1];
            var end = points[index];
            var length = GeographicDistance.Kilometers(start, end);
            var count = Math.Max(1, (int)Math.Ceiling(length / spacingKilometers));
            for (var step = 1; step <= count; step++)
            {
                distance += length / count;
                var point = step == count ? end : Interpolate(start, end, (double)step / count);
                result.Add((point, distance, step == count));
            }
        }
        return result;
    }

    private static GeoPoint Interpolate(GeoPoint start, GeoPoint end, double fraction) =>
        Antimeridian.Interpolate(start, end, fraction, normalizeLongitude: true);

    internal IReadOnlyList<GeoPoint>? FindDetour(
        GeoPoint start,
        GeoPoint end,
        double clearanceKilometers,
        CancellationToken token,
        bool expanded = false
    ) {
        bool Clear(GeoPoint a, GeoPoint b, CancellationToken searchToken) =>
            reference.IsClear(a, b, clearanceKilometers, searchToken);

        try
        {
            var reverse = start.Latitude > end.Latitude ||
                (start.Latitude == end.Latitude && start.Longitude > end.Longitude);
            var canonicalStart = reverse ? end : start;
            var canonicalEnd = reverse ? start : end;
            var distance = GeographicDistance.Kilometers(canonicalStart, canonicalEnd);
            if (clearanceKilometers > 0 && distance >= 75)
            {
                var openWater = TryStraightOffshorePath(canonicalStart, canonicalEnd, distance, clearanceKilometers, token);
                if (openWater is not null) return reverse ? openWater.Reverse().ToArray() : openWater;
            }
            var finder = clearanceKilometers > 0 && (expanded || distance >= 150)
                ? new CoastalPathFinder(Clear, Math.Clamp(distance * 0.35, 80, 350), 1_500, expanded)
                : new CoastalPathFinder(Clear);
            var route = finder.Find(canonicalStart, canonicalEnd, token);
            return reverse ? route.Reverse().ToArray() : route;
        }
        catch (MaritimeRouteUnavailableException)
        {
            return null;
        }
    }

    internal static GeoPoint OffshoreOffset(GeoPoint start, GeoPoint end, double fraction, double offset)
    {
        var middle = Interpolate(start, end, 0.5);
        var scale = Math.Max(0.1, Math.Cos(middle.Latitude * Math.PI / 180));
        var east = Antimeridian.ShortestDelta(start.Longitude, end.Longitude) * scale;
        var north = end.Latitude - start.Latitude;
        var span = Math.Sqrt(east * east + north * north);
        if (span == 0) return start;
        var point = Interpolate(start, end, fraction);
        var degrees = offset / 110.5;
        return new GeoPoint(
            point.Latitude + degrees * east / span,
            Antimeridian.Normalize(point.Longitude - degrees * north / (span * scale))
        );
    }

    internal IReadOnlyList<GeoPoint>? TryStraightOffshorePath(
        GeoPoint start,
        GeoPoint end,
        double distance,
        double clearance,
        CancellationToken token,
        bool wider = false
    ) {
        if (reference.IsClear(start, end, clearance, token)) return [start, end];
        GeoPoint OffsetPoint(double fraction, double offset) => OffshoreOffset(start, end, fraction, offset);
        // A single midpoint can still cut across the islands near either end of a
        // long coast. Test a wider shoulder on both sides, including the rejoins.
        if (wider && distance > 2 * PreferredWindowKilometers)
        {
            foreach (var factor in new[] { 5, 4, 6, 3, 2 })
            {
                var lateral = factor * clearance;
                if (lateral > distance / 2) continue;
                foreach (var side in new[] { -1, 1 })
                {
                    var center = OffsetPoint(0.5, side * lateral);
                    if (!reference.IsClear(center, center, clearance, token)) continue;
                    var near = OffsetPoint(0.125, side * lateral);
                    if (!reference.IsClear(start, near, clearance, token) || !reference.IsClear(near, center, clearance, token)) continue;
                    if (reference.IsClear(center, end, clearance, token)) return [start, near, center, end];
                    foreach (var fraction in new[] { 0.9, 0.85 })
                    {
                        var far = OffsetPoint(fraction, side * (lateral + clearance));
                        if (reference.IsClear(far, end, clearance, token) && reference.IsClear(center, far, clearance, token))
                        {
                            return [start, near, center, far, end];
                        }
                    }
                }
            }
        }
        foreach (var offset in new[] { clearance, 2 * clearance, 4 * clearance })
        {
            if (offset > distance / 2) break;
            foreach (var side in new[] { -1, 1 })
            {
                var waypoint = OffsetPoint(0.5, side * offset);
                if (reference.IsClear(start, waypoint, clearance, token) &&
                    reference.IsClear(waypoint, end, clearance, token))
                {
                    return [start, waypoint, end];
                }
                var first = OffsetPoint(1d / 3, side * offset);
                var second = OffsetPoint(2d / 3, side * offset);
                if (reference.IsClear(start, first, clearance, token) &&
                    reference.IsClear(first, second, clearance, token) &&
                    reference.IsClear(second, end, clearance, token))
                {
                    return [start, first, second, end];
                }
            }
        }
        return null;
    }

    private bool IsAcceptable(IReadOnlyList<GeoPoint> candidate, double originalKilometers, double clearanceKilometers, CancellationToken token)
    {
        var candidateKilometers = candidate.Zip(candidate.Skip(1))
            .Sum(edge => GeographicDistance.Kilometers(edge.First, edge.Second));
        return candidateKilometers <= originalKilometers * MaximumDetourRatio &&
            candidateKilometers - originalKilometers <= MaximumDetourExtraKilometers &&
            candidate.Zip(candidate.Skip(1)).All(edge => reference.Check(edge.First, edge.Second, clearanceKilometers, token) == GlobalLandReference.SegmentStatus.CoveredClear);
    }

    private static bool IsProtected(GeoPoint start, GeoPoint end, IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks) =>
        start.IsPortReference || end.IsPortReference || protectedLinks.Contains((start, end)) || protectedLinks.Contains((end, start));

    private static bool IsTerminalTransition(GeoPoint start, GeoPoint end, IReadOnlyList<GeoPoint> terminals) =>
        terminals.Any(
            terminal => GeographicDistance.Kilometers(terminal, start) < TerminalTransitionKilometers &&
                GeographicDistance.Kilometers(terminal, end) < TerminalTransitionKilometers
        );
}

internal enum RepairStage { RankExits, JoinedCorridor, LocalClearance }
