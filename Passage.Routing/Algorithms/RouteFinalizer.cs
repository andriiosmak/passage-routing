using Passage.Routing.Approaches;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using System.Diagnostics;

namespace Passage.Routing.Algorithms;

// Owns final shoreline repair, validation and the status returned for a selected candidate.
internal sealed class RouteFinalizer(MaritimeNetwork network, bool requireGlobalIndex, bool warnOnLandIntersection, bool requireCheckedResult, StrictGeography geography)
{
    internal RouteCalculation Complete(
        IReadOnlyList<GeoPoint> points,
        double distance,
        IReadOnlyList<GeoPoint> inputs,
        long started,
        CancellationToken token,
        bool strict = false,
        IReadOnlyList<GeoPoint>? terminalStops = null
    ) {
        var uncertain = false;
        var status = RouteValidationStatus.RegionalOnly;
        var caseId = OpenSeaClearanceDiagnostics.CurrentCaseId ?? "unspecified";
        if (requireCheckedResult && (network.Coastline is null || OpenSeaClearanceConfiguration.Mode != OpenSeaClearanceConfiguration.ModeValue.Enabled))
        {
            OpenSeaClearanceDiagnostics.Record("strict-rejected", "global-refinement-unavailable", "Enabled mode or coastline data is unavailable.");
            throw new InvalidOperationException("Global shoreline refinement unavailable.");
        }
        if (network.Coastline is { } coastline)
        {
            var protectedPoints = inputs.ToHashSet();
            protectedPoints.UnionWith(points.Where(PortApproachCatalog.IsApproachWaypoint));
            protectedPoints.UnionWith(points.Where(network.PassageWaypoints.Contains));
            var protectedLinks = network.PassageLinks.ToHashSet();
            var verifiedFairwayLinks = new HashSet<(GeoPoint, GeoPoint)>();
            var verifiedFairwaySources = new HashSet<string>(StringComparer.Ordinal);
            foreach (var input in inputs)
            {
                if (PortApproachCatalog.HarbourApproach(input) is { } guide)
                {
                    protectedLinks.UnionWith(guide.Zip(guide.Skip(1)));
                }
                if (PortApproachCatalog.VerifiedFairway(input) is { } fairway)
                {
                    var links = fairway.Guide.Zip(fairway.Guide.Skip(1)).ToArray();
                    if (CanUseVerifiedFairwayLinks(
                            fairway.Source,
                            links,
                            coastline.PreservesMappedStructures
                        ))
                    {
                        verifiedFairwayLinks.UnionWith(links);
                        verifiedFairwaySources.Add(fairway.Source);
                    }
                    else
                    {
                        OpenSeaClearanceDiagnostics.Record(
                            "verified-fairway-rejected",
                            "saved-guide-crosses-mapped-structure",
                            $"source={fairway.Source}; links={links.Length}; structureSafe={links.Count(link => coastline.PreservesMappedStructures(link.First, link.Second))}"
                        );
                    }
                }
            }
            var enabled = OpenSeaClearanceConfiguration.Mode == OpenSeaClearanceConfiguration.ModeValue.Enabled;
            var localRefineStarted = Stopwatch.GetTimestamp();
            var locallyRefined = new OpenSeaClearanceRefiner(coastline, geography).Refine(points, protectedPoints, protectedLinks, token);
            var baseline = !points.SequenceEqual(locallyRefined) && strict && locallyRefined.Count > 2
                ? CoastalApproachShortener.ShortenStrict(locallyRefined, coastline, protectedPoints, token, offshoreOnly: true)
                : locallyRefined;
            // Compare every proposed repair against the same immutable, locally validated path.
            var originalRun = new Lazy<(int Start, int End)?>(() => FindClearanceRun(baseline, coastline, token));
            bool PreservesEstablishedClearance(IReadOnlyList<GeoPoint> trial) =>
                baseline.SequenceEqual(trial) || originalRun.Value is null || FindClearanceRun(trial, coastline, token) is not null;

            var localRefineMilliseconds = Stopwatch.GetElapsedTime(localRefineStarted).TotalMilliseconds;
            var candidate = baseline;
            // Ordered edges belong only to this accepted baseline and its current clearance policy.
            var knownEdges = new Lazy<HashSet<(GeoPoint, GeoPoint)>>(() => DirectedEdges(baseline));
            var requiresStrictWater = strict || inputs.Any(point => point.IsCoordinateEndpoint);
            // Refinement and publication check the same shoreline for this request.
            // Share decoded polygons and complete edge checks, never a partial search result.
            var detour = enabled && OpenSeaClearanceConfiguration.Reference is { } shorelineIndex
                ? new GlobalLandDetourRefiner(shorelineIndex, geography, coastline, requiresStrictWater)
                : null;
            var global = detour?.SearchIndex;
            var globalRefineMilliseconds = 0d;
            if (enabled && global is null)
            {
                if (requireCheckedResult)
                {
                    OpenSeaClearanceDiagnostics.Record("strict-rejected", "index-unavailable", "Enabled mode has no loaded global index.");
                    throw new InvalidOperationException("Global shoreline index unavailable.");
                }
                OpenSeaClearanceDiagnostics.Record("fallback", "index-unavailable", $"case={caseId}");
                OpenSeaClearanceDiagnostics.Trace("OpenSeaClearance mode=Enabled decision=retain-established fallback=index-unavailable");
                uncertain = true;
                status = RouteValidationStatus.ShorelineUnavailable;
                points = baseline;
                distance = GeographicDistance.NauticalMiles(points);
            }
            else
            {
                if (global is not null && detour is not null)
                {
                    if (!points.SequenceEqual(baseline) &&
                        !IsGloballyLandClear(baseline, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true))
                    {
                        candidate = points;
                    }
                    // Keep the normal search envelope for long crossings and optional
                    // clearance changes. A short harbour leg can spend most of its time
                    // repairing just one obstructed approach, regardless of voyage length.
                    var elapsed = Stopwatch.GetElapsedTime(started);
                    const double coastalLegNauticalMiles = 250;
                    var standaloneLimit = Math.Clamp(distance, 3000, 6500);
                    var searchTime = requireCheckedResult
                        ? TimeSpan.FromSeconds(11) - elapsed
                        : TimeSpan.FromMilliseconds(Math.Min(standaloneLimit, 8000 - elapsed.TotalMilliseconds));
                    // Give known land intersections the checked-route repair budget.
                    // Optional widening still has its original cutoff.
                    var optionalTime = searchTime;
                    var repairLimit = TimeSpan.FromSeconds(distance <= coastalLegNauticalMiles ? 18 : 11);
                    if (!requireCheckedResult && elapsed < repairLimit &&
                        !IsGloballyLandClear(candidate, protectedLinks, global, token, terminalStops, verifiedFairwayLinks,
                            includeProtectedTransitions: true))
                    {
                        searchTime = repairLimit - elapsed;
                        if (distance <= coastalLegNauticalMiles) optionalTime = searchTime;
                    }
                    var globalRefineStarted = Stopwatch.GetTimestamp();
                    candidate = detour.Refine(
                            candidate,
                            terminalStops ?? [],
                            protectedLinks,
                            token,
                            protectedPoints,
                            searchTime,
                            optionalTime
                        );
                    var search = detour.SearchIndex;
                    if (!IsGloballyLandClear(candidate, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true))
                    {
                        var detoured = new List<GeoPoint> { candidate[0] };
                        foreach (var (start, end) in candidate.Zip(candidate.Skip(1)))
                        {
                            if (!start.IsPortReference && !end.IsPortReference && !IsProtected(start, end, network.PassageLinks) &&
                                !IsVerifiedFairwayLink(start, end, verifiedFairwayLinks) &&
                                global.Check(start, end, 0, token) == GlobalLandReference.SegmentStatus.LandIntersection)
                            {
                                // Terminal joins still need checked water. Preserve both end points
                                // and try small bends near either end of an obstructed chord.
                                bool ClearLeg(GeoPoint a, GeoPoint b, CancellationToken ct) =>
                                    search.IsClear(a, b, 0, ct) && coastline.PreservesMappedRestrictions(a, b) && coastline.CanTravel(a, b);
                                var path = CheckedHarbourJoin.Find(start, end, ClearLeg, token);
                                if (path is not null) detoured.AddRange(path.Skip(1).SkipLast(1));
                            }
                            detoured.Add(end);
                        }
                        candidate = detoured;
                    }
                    if (!PreservesCheckedWater(baseline, candidate, coastline, requiresStrictWater, token, knownEdges.Value))
                    {
                        var repaired = new List<GeoPoint> { candidate[0] };
                        bool Clear(GeoPoint a, GeoPoint b, CancellationToken ct) =>
                            coastline.CanTravel(a, b) && coastline.PreservesMappedRestrictions(a, b) &&
                            (!requiresStrictWater || geography.CanTravel(a, b, ct)) &&
                            search.IsClear(a, b, 0, ct);
                        for (var i = 1; i < candidate.Count; i++)
                        {
                            var a = repaired[^1];
                            var b = candidate[i];
                            if (!a.IsPortReference && !b.IsPortReference && !knownEdges.Value.Contains((a, b)) &&
                                !protectedLinks.Contains((a, b)) && !protectedLinks.Contains((b, a)) && !Clear(a, b, token))
                            {
                                var finder = new CoastalPathFinder(Clear);
                                var path = finder.TryFindFineShortcut(a, b, GeographicDistance.Kilometers(a, b) * 2, token);
                                if (path is null && i + 1 < candidate.Count && !protectedPoints.Contains(b) &&
                                    !b.IsCoordinateEndpoint && !baseline.Contains(b))
                                {
                                    var next = candidate[i + 1];
                                    if (!next.IsPortReference && !protectedLinks.Contains((b, next)) && !protectedLinks.Contains((next, b)))
                                    {
                                        path = finder.TryFindFineShortcut(a, next, GeographicDistance.Kilometers(a, next) * 2, token);
                                        if (path is not null)
                                        {
                                            b = next;
                                            i++;
                                        }
                                    }
                                }
                                if (path is not null) repaired.AddRange(path.Skip(1).SkipLast(1));
                            }
                            repaired.Add(b);
                        }
                        candidate = repaired;
                    }
                    if (!PreservesCheckedWater(baseline, candidate, coastline, requiresStrictWater, token, knownEdges.Value))
                    {
                        candidate = ReconnectObstructedLegs(candidate, inputs.ToHashSet(), coastline, search, token);
                    }
                    if (!PreservesEstablishedClearance(candidate))
                    {
                        // A global shortcut can remove the only offshore run covered by the local
                        // shoreline. Restore its original span between shared anchors before
                        // trying offsets. The complete route still goes through final validation.
                        if (originalRun.Value is { } run)
                        {
                            var restored = RestoreClearanceSection(baseline, candidate, run);
                            if (restored is not null &&
                                PreservesCheckedWater(baseline, restored, coastline, requiresStrictWater, token, knownEdges.Value) &&
                                PreservesEstablishedClearance(restored) &&
                                IsGloballyLandClear(restored, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true))
                            {
                                candidate = restored;
                            }
                        }
                    }
                    if (!PreservesEstablishedClearance(candidate))
                    {
                        var target = StrictGeography.PreferredOffshoreClearanceKilometers;
                        // Search the same physical legs first in either voyage direction.
                        var reverse = GlobalLandDetourRefiner.IsReverse(candidate[0], candidate[^1]);
                        for (var step = 1; step < candidate.Count; step++)
                        {
                            var i = reverse ? candidate.Count - step : step;
                            var a = candidate[i - 1];
                            var b = candidate[i];
                            if (a.IsPortReference || b.IsPortReference || protectedLinks.Contains((a, b)) ||
                                protectedLinks.Contains((b, a)) || GeographicDistance.Kilometers(a, b) < target ||
                                !coastline.HasShortcutCoverage(a, b)) continue;
                            foreach (var offset in new[] { -5d, 5d, -10d, 10d, -15d, 15d, -20d, 20d, -25d, 25d })
                            {
                                var bend = GlobalLandDetourRefiner.OffshoreOffset(a, b, 0.5, reverse ? -offset : offset);
                                if (!global.IsClear(a, bend, 0, token) || !global.IsClear(bend, b, 0, token)) continue;
                                var trial = new GeoPoint[candidate.Count + 1];
                                for (var vertex = 0; vertex < trial.Length; vertex++)
                                    trial[vertex] = vertex == i ? bend : candidate[vertex < i ? vertex : vertex - 1];
                                if (!PreservesEstablishedClearance(trial) ||
                                    !PreservesCheckedWater(baseline, trial, coastline, requiresStrictWater, token, knownEdges.Value)) continue;
                                candidate = trial;
                                break;
                            }
                            if (PreservesEstablishedClearance(candidate)) break;
                        }
                    }
                    if (requireGlobalIndex) candidate = OptionalChannel.RemoveLoops(candidate, protectedPoints);
                    globalRefineMilliseconds = Stopwatch.GetElapsedTime(globalRefineStarted).TotalMilliseconds;
                }

                var globalValidationStarted = Stopwatch.GetTimestamp();
                var globallyClear = !enabled || global is null ||
                    IsGloballyLandClear(candidate, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true);
                var globalValidationMilliseconds = Stopwatch.GetElapsedTime(globalValidationStarted).TotalMilliseconds;
                var establishedDistance = GeographicDistance.NauticalMiles(baseline);
                var candidateDistance = GeographicDistance.NauticalMiles(candidate);
                var verifiedFairwayChordCount = CountVerifiedFairwayChords(candidate, verifiedFairwayLinks);
                var verifiedFairwayChordDetail = DescribeVerifiedFairwayChords(candidate, verifiedFairwayLinks);
                var verifiedFairwayDetail = verifiedFairwayChordCount == 0
                    ? "verifiedFairwayChords=0"
                    : $"verifiedFairwayChords={verifiedFairwayChordCount}; verifiedFairwaySources={string.Join(',', verifiedFairwaySources.Order(StringComparer.Ordinal))}; verifiedFairwayLinks={verifiedFairwayChordDetail}";
                // Prefer the validated search input when a proposed shortcut loses checked water.
                if (global is not null && globallyClear && !candidate.SequenceEqual(baseline) &&
                    (!PreservesCheckedWater(baseline, candidate, coastline, requiresStrictWater, token, knownEdges.Value) ||
                        !PreservesEstablishedClearance(candidate)) &&
                    IsGloballyLandClear(baseline, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true))
                {
                    candidate = baseline;
                    candidateDistance = establishedDistance;
                }
                var compatible = globallyClear && (!enabled || global is null ||
                    (PreservesCheckedWater(baseline, candidate, coastline, requiresStrictWater, token, knownEdges.Value) &&
                        PreservesEstablishedClearance(candidate)));
                if (compatible)
                {
                    points = candidate;
                    distance = GeographicDistance.NauticalMiles(points);
                    OpenSeaClearanceDiagnostics.Record(
                        candidate.SequenceEqual(baseline) ? "accepted-unchanged" : "accepted-changed",
                        details: $"indexLoaded={global is not null}; globallyClear={globallyClear}; candidatePoints={candidate.Count}; establishedDistanceNm={establishedDistance:F2}; candidateDistanceNm={candidateDistance:F2}; {verifiedFairwayDetail}; localRefineMs={localRefineMilliseconds:F2}; globalRefineMs={globalRefineMilliseconds:F2}; globalValidationMs={globalValidationMilliseconds:F2}",
                        geometry: candidate
                    );
                    if (enabled && global is not null && !candidate.SequenceEqual(baseline))
                    {
                        OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance mode=Enabled case={caseId} decision=accept-global-detour establishedDistanceNm={establishedDistance:F2} candidateDistanceNm={candidateDistance:F2}");
                    }
                }
                else if (requireCheckedResult)
                {
                    if (verifiedFairwayChordCount > 0)
                    {
                        OpenSeaClearanceDiagnostics.Record(
                            "verified-fairway-exemption",
                            "authoritative-saved-guide",
                            $"chords={verifiedFairwayChordCount}; links={verifiedFairwayChordDetail}; sources={string.Join(',', verifiedFairwaySources.Order(StringComparer.Ordinal))}",
                            candidate
                        );
                    }
                    var reason = globallyClear ? "checked-water-validation" : "candidate-land-or-missing-coverage";
                    var violations = global is null
                        ? (Intersections: 0, Unavailable: 1, OverlapKilometers: 0d)
                        : CountGlobalLandViolations(candidate, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true);
                    var issues = global is null
                        ? "global-index-unavailable"
                        : DescribeGlobalLandViolations(candidate, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true);
                    if (warnOnLandIntersection && violations.Unavailable == 0 && global is not null && candidate.Count >= 2 && candidateDistance > 0)
                    {
                        return PublishWarning(candidate, candidateDistance, reason, issues, violations.Intersections, violations.Unavailable, token);
                    }
                    else
                    {
                        OpenSeaClearanceDiagnostics.Record(
                            "strict-rejected",
                            reason,
                            $"indexLoaded={global is not null}; intersections={violations.Intersections}; overlapKm={violations.OverlapKilometers:F3}; missingCoverage={violations.Unavailable}; establishedDistanceNm={establishedDistance:F2}; candidateDistanceNm={candidateDistance:F2}; {verifiedFairwayDetail}; localRefineMs={localRefineMilliseconds:F2}; globalRefineMs={globalRefineMilliseconds:F2}; globalValidationMs={globalValidationMilliseconds:F2}; issues={issues}",
                            candidate
                        );
                        if (requireGlobalIndex)
                        {
                            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
                        }
                        throw new InvalidOperationException(globallyClear ? "Water validation failed" : "Land intersection or missing coverage");
                    }
                }
                else if (global is not null && !candidate.SequenceEqual(locallyRefined) &&
                    IsGloballyLandClear(locallyRefined, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true))
                {
                    points = locallyRefined;
                    distance = GeographicDistance.NauticalMiles(points);
                    OpenSeaClearanceDiagnostics.Record("fallback", "post-shortening-land-intersection", $"case={caseId}; points={locallyRefined.Count}", locallyRefined);
                    OpenSeaClearanceDiagnostics.Trace("OpenSeaClearance mode=Enabled decision=retain-refined fallback=post-shortening-land-intersection");
                }
                else if (global is not null)
                {
                    var issues = DescribeGlobalLandViolations(candidate, protectedLinks, global, token, terminalStops, verifiedFairwayLinks);
                    var reason = globallyClear ? "existing-water-validation" : "candidate-land-or-missing-coverage";
                    OpenSeaClearanceDiagnostics.Record(
                        "fallback",
                        reason,
                        $"case={caseId}; establishedDistanceNm={establishedDistance:F2}; candidateDistanceNm={candidateDistance:F2}; issues={issues}",
                        candidate
                    );
                    OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance mode=Enabled decision=retain-established fallback={reason} establishedDistanceNm={establishedDistance:F2} candidateDistanceNm={candidateDistance:F2} unresolvedCandidate={issues}");
                    points = baseline;
                    distance = GeographicDistance.NauticalMiles(points);
                }
            }
            if (enabled && global is { } reference)
            {
                var (intersections, unavailable, overlapKm) = CountGlobalLandViolations(points, protectedLinks, reference, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true);
                var fairwayChords = CountVerifiedFairwayChords(points, verifiedFairwayLinks);
                if (fairwayChords > 0)
                {
                    OpenSeaClearanceDiagnostics.Record(
                        "verified-fairway-exemption",
                        "authoritative-saved-guide",
                        $"chords={fairwayChords}; links={DescribeVerifiedFairwayChords(points, verifiedFairwayLinks)}; sources={string.Join(',', verifiedFairwaySources.Order(StringComparer.Ordinal))}",
                        points
                    );
                }
                var assessment = new RouteAssessment(intersections, unavailable, overlapKm);
                status = assessment.Status;
                if (!assessment.IsClear)
                {
                    uncertain = true;
                    if (requireCheckedResult) assessment.RequirePublishable(warnOnLandIntersection);
                    OpenSeaClearanceDiagnostics.Record(
                        "unresolved-output",
                        unavailable > 0 ? "missing-coverage" : "land-intersection",
                        $"landIntersections={intersections}; landOverlapKm={overlapKm:F3}; missingCoverage={unavailable}",
                        points
                    );
                    OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance mode=Enabled decision=retain-established fallback=unresolved-baseline landIntersections={intersections} landOverlapKm={overlapKm:F3} missingCoverage={unavailable}");
                }
            }
        }
        return new RouteCalculation(Array.AsReadOnly(Antimeridian.Unwrap(points)), distance) { ValidationUncertain = uncertain, Status = status };
    }

    internal static RouteCalculation PublishWarning(
        IReadOnlyList<GeoPoint> candidate, double candidateDistance, string reason, string issues,
        int intersections, int unavailable, CancellationToken token
    ) {
        // Testing mode exposes the indexed candidate without certifying it as checked water.
        token.ThrowIfCancellationRequested();
        OpenSeaClearanceDiagnostics.Record("indexed-warning", reason, issues, candidate);
        OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance decision=accept-indexed-with-warning reason={reason} intersections={intersections} unavailable={unavailable}");
        return new RouteCalculation(Array.AsReadOnly(Antimeridian.Unwrap(candidate)), candidateDistance)
        {
            ValidationUncertain = true,
            Status = new RouteAssessment(intersections, unavailable, 0).Status
        };
    }

    internal static void LogGlobalClearanceShadow(
        IReadOnlyList<GeoPoint> points,
        IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks,
        IReadOnlyList<GeoPoint> terminalStops,
        CancellationToken token
    ) {
        var started = Stopwatch.GetTimestamp();
        var reference = OpenSeaClearanceConfiguration.Reference;
        if (reference is null)
        {
            OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance mode=Shadow decision=unavailable fallback=index-missing chords={Math.Max(0, points.Count - 1)} elapsedMs={Stopwatch.GetElapsedTime(started).TotalMilliseconds}");
            return;
        }
        var intersections = 0;
        var deficient = 0;
        var clear = 0;
        var unavailable = 0;
        var overlapKilometers = 0.0;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromMilliseconds(500));
        var fallback = "none";
        try
        {
            for (var index = 1; index < points.Count; index++)
            {
                budget.Token.ThrowIfCancellationRequested();
                if (IsProtected(points[index - 1], points[index], protectedLinks) || IsTerminalTransition(points[index - 1], points[index], terminalStops)) continue;
                var assessment = reference.Inspect(points[index - 1], points[index], StrictGeography.PreferredOffshoreClearanceKilometers, budget.Token);
                switch (assessment.Status)
                {
                    case GlobalLandReference.SegmentStatus.LandIntersection:
                        intersections++;
                        overlapKilometers += assessment.LandOverlapKilometers;
                        break;
                    case GlobalLandReference.SegmentStatus.ClearanceDeficient: deficient++; break;
                    case GlobalLandReference.SegmentStatus.CoveredClear: clear++; break;
                    default: unavailable++; break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            fallback = token.IsCancellationRequested ? "request-cancelled" : "shadow-budget-exhausted";
        }
        OpenSeaClearanceDiagnostics.Trace($"OpenSeaClearance mode=Shadow decision=observe landIntersections={intersections} landOverlapKm={overlapKilometers:F3} clearanceDeficient={deficient} coveredClear={clear} missingCoverage={unavailable} fallback={fallback} elapsedMs={Stopwatch.GetElapsedTime(started).TotalMilliseconds}");
    }

    private static bool IsGloballyLandClear(
        IReadOnlyList<GeoPoint> points,
        IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks,
        GlobalLandReference reference,
        CancellationToken token,
        IReadOnlyList<GeoPoint>? terminalStops,
        IReadOnlySet<(GeoPoint, GeoPoint)> verifiedFairwayLinks,
        bool includeProtectedTransitions = false
    ) {
        // Only diagnostics need the length of each overlap. Reject the first
        // blocked or unavailable edge without doing polygon overlays on later legs.
        for (var i = 1; i < points.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var a = points[i - 1];
            var b = points[i];
            if (a.IsPortReference || b.IsPortReference || IsVerifiedFairwayLink(a, b, verifiedFairwayLinks)) continue;
            if (!includeProtectedTransitions && (IsProtected(a, b, protectedLinks) || IsTerminalTransition(a, b, terminalStops))) continue;
            if (reference.Check(a, b, 0, token) != GlobalLandReference.SegmentStatus.CoveredClear) return false;
        }
        return true;
    }

    internal static (int Intersections, int Unavailable, double OverlapKilometers) CountGlobalLandViolations(
        IReadOnlyList<GeoPoint> points,
        IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks,
        GlobalLandReference reference,
        CancellationToken token,
        IReadOnlyList<GeoPoint>? terminalStops,
        IReadOnlySet<(GeoPoint, GeoPoint)> verifiedFairwayLinks,
        bool includeProtectedTransitions = false
    ) {
        var intersections = 0;
        var unavailable = 0;
        var overlapKilometers = 0.0;
        for (var index = 1; index < points.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var start = points[index - 1];
            var end = points[index];
            if (IsVerifiedFairwayLink(start, end, verifiedFairwayLinks)) continue;
            if (!includeProtectedTransitions &&
                (IsProtected(start, end, protectedLinks) || IsTerminalTransition(start, end, terminalStops))) continue;
            // Directory reference links are omitted from the public water line.
            if (start.IsPortReference || end.IsPortReference) continue;
            var assessment = reference.Inspect(start, end, 0, token);
            switch (assessment.Status)
            {
                case GlobalLandReference.SegmentStatus.LandIntersection:
                    intersections++;
                    overlapKilometers += assessment.LandOverlapKilometers;
                    break;
                case GlobalLandReference.SegmentStatus.Unavailable: unavailable++; break;
            }
        }
        return (intersections, unavailable, overlapKilometers);
    }

    internal static string DescribeGlobalLandViolations(
        IReadOnlyList<GeoPoint> points,
        IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks,
        GlobalLandReference reference,
        CancellationToken token,
        IReadOnlyList<GeoPoint>? terminalStops,
        IReadOnlySet<(GeoPoint, GeoPoint)> verifiedFairwayLinks,
        bool includeProtectedTransitions = false
    ) {
        var issues = new List<string>();
        for (var index = 1; index < points.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var start = points[index - 1];
            var end = points[index];
            if (IsVerifiedFairwayLink(start, end, verifiedFairwayLinks)) continue;
            if (!includeProtectedTransitions &&
                (IsProtected(start, end, protectedLinks) || IsTerminalTransition(start, end, terminalStops))) continue;
            // Directory reference links are omitted from the public water line.
            if (start.IsPortReference || end.IsPortReference) continue;
            var assessment = reference.Inspect(start, end, 0, token);
            if (assessment.Status is GlobalLandReference.SegmentStatus.LandIntersection or GlobalLandReference.SegmentStatus.Unavailable)
            {
                issues.Add($"{index - 1}:{assessment.Status}:{start.Latitude:F4},{start.Longitude:F4}-{end.Latitude:F4},{end.Longitude:F4}");
            }
        }
        return string.Join('|', issues);
    }

    private static int CountVerifiedFairwayChords(
        IReadOnlyList<GeoPoint> points,
        IReadOnlySet<(GeoPoint, GeoPoint)> verifiedFairwayLinks
    ) => points.Zip(points.Skip(1)).Count(edge => IsVerifiedFairwayLink(edge.First, edge.Second, verifiedFairwayLinks));

    private static string DescribeVerifiedFairwayChords(
        IReadOnlyList<GeoPoint> points,
        IReadOnlySet<(GeoPoint, GeoPoint)> verifiedFairwayLinks
    ) => string.Join(
        '|',
        points.Zip(points.Skip(1)).Select((edge, index) => (edge, index))
            .Where(item => IsVerifiedFairwayLink(item.edge.First, item.edge.Second, verifiedFairwayLinks))
            .Select(item => $"{item.index}:{item.edge.First.Latitude:F6},{item.edge.First.Longitude:F6}-{item.edge.Second.Latitude:F6},{item.edge.Second.Longitude:F6}")
    );

    internal static bool CanUseVerifiedFairwayLinks(
        string? source,
        IReadOnlyList<(GeoPoint First, GeoPoint Second)> links,
        Func<GeoPoint, GeoPoint, bool> preservesMappedRestrictions
    ) => !string.IsNullOrWhiteSpace(source) && links.Count > 0 && links.All(link => preservesMappedRestrictions(link.First, link.Second));

    internal static bool IsVerifiedFairwayLink(
        GeoPoint start,
        GeoPoint end,
        IReadOnlySet<(GeoPoint, GeoPoint)> verifiedFairwayLinks
    ) => verifiedFairwayLinks.Contains((start, end)) || verifiedFairwayLinks.Contains((end, start));

    private static bool IsProtected(GeoPoint start, GeoPoint end, IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks) =>
        start.IsPortReference || end.IsPortReference || protectedLinks.Contains((start, end)) || protectedLinks.Contains((end, start));

    // A network chord can cross a newly mapped pier even after local refinement.
    // Reconnect only the obstructed reach, retaining coordinates and saved port guides.
    internal static IReadOnlyList<GeoPoint> ReconnectObstructedLegs(
        IReadOnlyList<GeoPoint> route,
        IReadOnlySet<GeoPoint> stops,
        Coastline coastline,
        GlobalLandReference search,
        CancellationToken token
    ) {
        bool Movable(GeoPoint point) => !point.IsPortReference && !point.IsCoordinateEndpoint &&
            !stops.Contains(point) && !PortApproachCatalog.IsApproachWaypoint(point);
        bool Blocked(GeoPoint point) => Movable(point) && !search.IsClear(point, point, 0, token);
        var finder = new CoastalPathFinder((a, b, ct) => search.IsClear(a, b, 0, ct));
        var result = new List<GeoPoint> { route[0] };
        for (var i = 1; i < route.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var end = route[i];
            if (result[^1] == end && Movable(end)) continue;
            if (result.Count > 1 && result[^2] == end && Movable(result[^1]) && Movable(end))
            {
                result.RemoveAt(result.Count - 1);
                continue;
            }
            if (!result[^1].IsPortReference && !end.IsPortReference && !coastline.PreservesMappedStructures(result[^1], end))
            {
                var first = result.Count - 1;
                var last = i;
                while (first > 0 && Blocked(result[first])) first--;
                while (last + 1 < route.Count && Blocked(route[last])) last++;
                var startAnchor = result[first];
                var endAnchor = route[last];
                var limit = GeographicDistance.Kilometers(startAnchor, endAnchor) * 2;
                var path = finder.TryFindFineShortcut(startAnchor, endAnchor, limit, token);
                if (path is not null)
                {
                    result.RemoveRange(first + 1, result.Count - first - 1);
                    result.AddRange(path.Skip(1));
                    i = last;
                    continue;
                }
            }
            result.Add(end);
        }
        return result;
    }

    private static HashSet<(GeoPoint, GeoPoint)> DirectedEdges(IReadOnlyList<GeoPoint> points)
    {
        var edges = new HashSet<(GeoPoint, GeoPoint)>(Math.Max(0, points.Count - 1));
        for (var i = 1; i < points.Count; i++) edges.Add((points[i - 1], points[i]));
        return edges;
    }

    internal static bool PreservesCheckedWater(
        IReadOnlyList<GeoPoint> baseline,
        IReadOnlyList<GeoPoint> candidate,
        Coastline coastline,
        bool strict,
        CancellationToken token,
        IReadOnlySet<(GeoPoint, GeoPoint)>? knownEdges = null
    ) {
        var existing = knownEdges ?? DirectedEdges(baseline);
        for (var i = 1; i < candidate.Count; i++)
        {
            var start = candidate[i - 1];
            var end = candidate[i];
            token.ThrowIfCancellationRequested();
            if (existing.Contains((start, end))) continue;
            if (start.IsPortReference && start == (baseline[0] with { IsPortReference = true }) && start == candidate[0] ||
                end.IsPortReference && end == (baseline[^1] with { IsPortReference = true }) && end == candidate[^1]) continue;
            if (start.IsPortReference || end.IsPortReference) return false;
            if (!coastline.CanTravel(start, end) || !coastline.PreservesMappedRestrictions(start, end)) return false;
            if (strict && !StrictGeography.Shared.CanTravel(start, end, token)) return false;
        }
        return true;
    }

    internal static IReadOnlyList<GeoPoint>? RestoreClearanceSection(
        IReadOnlyList<GeoPoint> baseline,
        IReadOnlyList<GeoPoint> candidate,
        (int Start, int End) run
    ) {
        var anchors = candidate.ToList();
        var first = run.Start;
        var last = run.End;
        while (first > 0 && !anchors.Contains(baseline[first])) first--;
        while (last < baseline.Count - 1 && !anchors.Contains(baseline[last])) last++;
        var begin = anchors.IndexOf(baseline[first]);
        var finish = anchors.IndexOf(baseline[last]);
        if (begin < 0 || finish <= begin) return null;
        return candidate.Take(begin)
            .Concat(baseline.Skip(first).Take(last - first + 1))
            .Concat(candidate.Skip(finish + 1))
            .ToArray();
    }

    internal static (int Start, int End)? FindClearanceRun(
        IReadOnlyList<GeoPoint> points, Coastline coastline, CancellationToken token
    ) => ClearanceRunAnalysis.FindClearanceRun(points, coastline, token);

    private static bool IsTerminalTransition(GeoPoint start, GeoPoint end, IReadOnlyList<GeoPoint>? terminals) =>
        terminals?.Any(
            terminal => GeographicDistance.Kilometers(terminal, start) < StrictGeography.PreferredOffshoreClearanceKilometers &&
                GeographicDistance.Kilometers(terminal, end) < StrictGeography.PreferredOffshoreClearanceKilometers
        ) == true;

}
