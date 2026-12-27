using Passage.Routing.Approaches;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using System.Diagnostics;

namespace Passage.Routing.Algorithms;

// Coordinates network attachment, coastal refinement and strict validation for a resolved route.
internal sealed class RouteCalculator(MaritimeNetwork network, bool requireGlobalIndex = false, bool warnOnLandIntersection = false)
{
    internal RouteCalculation Calculate(IReadOnlyList<ResolvedRouteStop> stops, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Cold loading shared geography is not part of the per-voyage refinement budget.
        _ = StrictGeography.Shared;
        var started = Stopwatch.GetTimestamp();
        return SelectPath((token, bypass, found) => CalculatePath(stops, started, token, bypass, found), started, cancellationToken);
    }

    internal RouteCalculation SelectPath(
        Func<CancellationToken, IReadOnlyList<GeoPoint>?, Action<IReadOnlyList<GeoPoint>>?, RouteCalculation> calculate,
        long started,
        CancellationToken cancellationToken,
        Action<CancellationTokenSource, TimeSpan>? schedule = null
    ) {
        IReadOnlyList<GeoPoint>? raw = null;
        RouteCalculation original;
        try
        {
            original = calculate(cancellationToken, null, path => raw = path);
        }
        catch (MaritimeRouteUnavailableException error) when (raw is not null && error.Reason is MaritimeRouteFailure.ValidationUncertain or MaritimeRouteFailure.NoPath)
        {
            var recovery = OptionalChannel.FindBypass(network, raw, cancellationToken);
            if (recovery is null) throw;
            return calculate(cancellationToken, recovery, null);
        }
        if (raw is null) return original;
        // An optional comparison must not consume the API deadline after a route is available.
        var remaining = TimeSpan.FromSeconds(55) - Stopwatch.GetElapsedTime(started);
        if (remaining <= TimeSpan.Zero) return original;
        using var comparison = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (schedule is null) comparison.CancelAfter(remaining);
        else schedule(comparison, remaining);
        try
        {
            var bypass = OptionalChannel.FindBypass(network, raw, comparison.Token, original.Points);
            if (bypass is null) return original;
            var alternative = calculate(comparison.Token, bypass, null);
            comparison.Token.ThrowIfCancellationRequested();
            var useBypass = OptionalChannel.PreferBypass(original, alternative);
            OpenSeaClearanceDiagnostics.Record(
                useBypass ? "channel-bypassed" : "channel-retained",
                details: $"shortcutNm={original.DistanceNauticalMiles:F2}; bypassNm={alternative.DistanceNauticalMiles:F2}"
            );
            return useBypass ? alternative : original;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return original;
        }
        catch (MaritimeRouteUnavailableException)
        {
            return original;
        }
    }

    internal RouteCalculation CalculatePath(
        IReadOnlyList<ResolvedRouteStop> stops,
        long started,
        CancellationToken cancellationToken,
        IReadOnlyList<GeoPoint>? bypass,
        Action<IReadOnlyList<GeoPoint>>? found
    ) {
        cancellationToken.ThrowIfCancellationRequested();
        var geography = StrictGeography.Shared;
        foreach (var stop in stops.Where(stop => stop.IsCoordinate))
        {
            geography.ValidateCoordinateEndpoint(stop.Position);
            // Every incident segment includes the exact stop in its minimum-clearance check.
            if (!geography.CanTravel(stop.Position, stop.Position, cancellationToken))
            {
                throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
            }
        }
        var strict = stops.Any(stop => stop.IsCoordinate);
        var coordinateStops = stops.Select(stop => stop.IsCoordinate).ToArray();
        var inputs = stops.Select(stop => stop.Position).ToArray();
        var terminalStops = stops.Where(stop => !stop.IsCoordinate).Select(stop => stop.Position).ToArray();
        // An exact, strictly checked offshore chord is a complete candidate; network attachment
        // must not introduce a failing detour where no detour is needed.
        if (inputs.Length == 2 && coordinateStops[0] && coordinateStops[1] &&
            StrictGeography.Shared.CanTravel(inputs[0], inputs[1], cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var direct = SubdivideDirectRoute(inputs);
            var directDistance = GeographicDistance.NauticalMiles(direct);
            if (directDistance > 0 && (direct.Length == 2 || Enumerable.Range(1, direct.Length - 1)
                .All(index => geography.CanTravel(direct[index - 1], direct[index], cancellationToken))))
            {
                return Complete(direct, directDistance, inputs, started, cancellationToken, strict: true, terminalStops);
            }
        }
        // Keep the exact directory position when a local water path reaches it.
        // Retain the ordinary graph search for remote, inland or disconnected terminals.
        if (strict && inputs.Length == 2 &&
            requireGlobalIndex && network.Coastline is { } localCoast && GlobalLandReference.Shared is { } reference &&
            GeographicDistance.Kilometers(inputs[0], inputs[1]) is > 0 and <= 12)
        {
            var port = coordinateStops[0] ? inputs[1] : inputs[0];
            var coordinate = coordinateStops[0] ? inputs[0] : inputs[1];
            // Only a named terminal may use its catalogued berth. Keep the reference link
            // outside the checked water path and never snap either end of a GPS-only leg.
            var checkedWater = reference.ForSearch(localCoast, strict: true);
            var anchor = port;
            if (coordinateStops[0] != coordinateStops[1] &&
                PortApproachCatalog.HarbourApproach(port) is { Count: > 0 } guide)
            {
                var berth = guide[0] == port && guide.Count > 1 ? guide[1] : guide[0];
                var separation = GeographicDistance.Kilometers(port, berth);
                // A directory marker can be in the GPS clearance margin beside a quay.
                // In that case only a nearby catalogued water point is eligible. The
                // exact coordinate and the complete sailing leg still receive strict checks.
                if (berth != port && GeographicDistance.Kilometers(berth, coordinate) <= 12 &&
                    (checkedWater.Check(port, port, 0, cancellationToken) == GlobalLandReference.SegmentStatus.LandIntersection ||
                     (separation <= 0.15 && !geography.CanTravel(port, port, cancellationToken))))
                {
                    anchor = berth;
                }
            }
            if (anchor != coordinate && localCoast.IsWater(anchor) && geography.CanTravel(anchor, anchor, cancellationToken))
            {
                var search = new CoastalPathFinder(checkedWater);
                if (search.TryHarbourLeg(anchor, coordinate, cancellationToken) is { } leg)
                {
                    if (anchor != port)
                    {
                        leg = leg.Prepend(port with { IsPortReference = true }).ToArray();
                    }
                    var route = coordinateStops[0] ? leg.Reverse().ToArray() : leg;
                    return Complete(route, GeographicDistance.NauticalMiles(route), inputs, started, cancellationToken, strict: true, terminalStops);
                }
            }
        }
        var networkInputs = inputs.Select(
            (point, index) => network.Coastline is null ? point :
                coordinateStops[index] ? PortApproachCatalog.ExactApproach(point)?[^1] ?? point : PortApproachCatalog.NetworkApproach(point)
        ).ToArray();
        var snapped = networkInputs.Select(point => NetworkSnapper.Snap(point, network, cancellationToken)).ToArray();
        // Keep edge positions when vertex rounding collapses distinct stops.
        var needsProjection = Enumerable.Range(1, snapped.Length - 1).Any(index => snapped[index - 1] == snapped[index]);
        var attachments = needsProjection ? networkInputs.Select(point => NetworkSnapper.SnapToSegment(point, network, cancellationToken)).ToArray() : null;
        if (!needsProjection && inputs.Length == 2 &&
            (coordinateStops is [true, true] ||
             (coordinateStops is [false, false] && inputs.SequenceEqual(networkInputs) &&
              inputs.All(point => network.Coastline?.IsWater(point) == true &&
                                  PortApproachCatalog.HarbourApproach(point) is null &&
                                  PortApproachCatalog.VerifiedFairway(point) is null))))
        {
            // Sparse edges can send both ends away from the voyage. Only switch when
            // each projection also halves the distance to its network attachment.
            var span = GeographicDistance.Kilometers(inputs[0], inputs[1]);
            if (GeographicDistance.Kilometers(snapped[0], inputs[1]) > span &&
                GeographicDistance.Kilometers(snapped[1], inputs[0]) > span)
            {
                var projected = networkInputs.Select(point => NetworkSnapper.SnapToSegment(point, network, cancellationToken)).ToArray();
                if (projected.Select((attachment, index) =>
                    GeographicDistance.Kilometers(inputs[index], attachment.Point) * 2 <
                    GeographicDistance.Kilometers(inputs[index], snapped[index])).All(improved => improved))
                {
                    attachments = projected;
                }
            }
        }
        var combined = new List<GeoPoint>();
        double distance = 0;
        for (var i = 1; i < snapped.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<GeoPoint> leg;
            var sharedGateway = attachments is not null &&
                MaritimeNetwork.Identity(attachments[i - 1].Point) == MaritimeNetwork.Identity(attachments[i].Point);
            try
            {
                if (bypass is not null)
                {
                    leg = bypass;
                }
                else if (sharedGateway && network.Coastline is not null && inputs[i - 1] != inputs[i])
                {
                    // Distinct harbour/offshore positions can share a network gateway; route their approach through checked water.
                    leg = [];
                }
                else
                {
                    leg = attachments is not null ? ProjectedRouteFinder.Find(network, attachments[i - 1], attachments[i], cancellationToken) :
                        MaritimePathFinder.Find(network, snapped[i - 1], snapped[i], cancellationToken);
                }
                if (requireGlobalIndex && stops.Count == 2 && attachments is null)
                {
                    found?.Invoke(leg);
                }
                if (network.Coastline is { } coastline)
                {
                    leg = new CoastalRouteRefiner(coastline).Refine(leg, inputs[i - 1], inputs[i], cancellationToken, coordinateStops[i - 1], coordinateStops[i]);
                    // Reserve the existing open-sea refinement budget when improving a valid leg.
                    if (bypass is null && Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(2))
                    {
                        leg = new CoastalNetworkRecovery(network, coastline).TryFind(stops[i - 1], stops[i], leg, cancellationToken) ?? leg;
                    }
                }
            }
            catch (MaritimeRouteUnavailableException exception) when (bypass is null && exception.Reason == MaritimeRouteFailure.NoPath && network.Coastline is not null)
            {
                var recovered = new CoastalNetworkRecovery(network, network.Coastline).TryFind(stops[i - 1], stops[i], null, cancellationToken);
                if (recovered is null)
                {
                    throw;
                }
                leg = recovered;
            }
            distance += GeographicDistance.NauticalMiles(leg);
            if (combined.Count > 0 && combined[^1] != leg[0])
            {
                throw new InvalidOperationException("Maritime route legs do not join.");
            }
            combined.AddRange(combined.Count == 0 ? leg : leg.Skip(1));
        }
        if (strict)
        {
            for (var i = 1; i < combined.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!combined[i - 1].IsPortReference && !combined[i].IsPortReference &&
                    !StrictGeography.Shared.CanTravel(combined[i - 1], combined[i], cancellationToken))
                {
                    if (inputs.Length == 2)
                    {
                        // Run mixed repairs from the coordinate toward the port in either direction.
                        var reverse = !coordinateStops[0];
                        var candidate = reverse ? combined.AsEnumerable().Reverse().ToArray() : (IReadOnlyList<GeoPoint>)combined;
                        IReadOnlyList<GeoPoint> repaired;
                        try
                        {
                            repaired = StrictCoordinateRouteRefiner.Refine(candidate, cancellationToken, started);
                        }
                        catch (MaritimeRouteUnavailableException error) when (warnOnLandIntersection && error.Reason == MaritimeRouteFailure.ValidationUncertain)
                        {
                            // Still run the global indexed search on the connected network path.
                            return Complete(combined, distance, inputs, started, cancellationToken, strict: true, terminalStops) with { ValidationUncertain = true };
                        }
                        if (reverse)
                        {
                            repaired = repaired.Reverse().ToArray();
                        }
                        // The repair has already separated any schematic reference from the checked route.
                        var shortened = ShortenCheckedRoute(repaired, inputs, started, cancellationToken);
                        return Complete(shortened, GeographicDistance.NauticalMiles(shortened), inputs, started, cancellationToken, strict: true, terminalStops);
                    }
                    throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
                }
            }
        }
        if (strict)
        {
            var shortened = ShortenCheckedRoute(combined, inputs, started, cancellationToken);
            return Complete(shortened, GeographicDistance.NauticalMiles(shortened), inputs, started, cancellationToken, strict: true, terminalStops);
        }
        return Complete(combined, distance, inputs, started, cancellationToken, terminalStops: terminalStops);
    }

    private IReadOnlyList<GeoPoint> ShortenCheckedRoute(IReadOnlyList<GeoPoint> points, IReadOnlyList<GeoPoint> inputs, long started, CancellationToken token)
    {
        if (network.Coastline is not { } coastline || points.Count < 3 || Stopwatch.GetElapsedTime(started) >= TimeSpan.FromSeconds(7.5))
        {
            return points;
        }
        var protectedPoints = inputs.ToHashSet();
        protectedPoints.UnionWith(network.PassageWaypoints);
        return CoastalApproachShortener.ShortenStrict(points, coastline, protectedPoints, token);
    }

    internal RouteCalculation Complete(
        IReadOnlyList<GeoPoint> points,
        double distance,
        IReadOnlyList<GeoPoint> inputs,
        long started,
        CancellationToken token,
        bool strict = false,
        IReadOnlyList<GeoPoint>? terminalStops = null
    ) {
        var noFallback = requireGlobalIndex || Environment.GetEnvironmentVariable("PASSAGE_REQUIRE_GLOBAL_ROUTE") == "1";
        var caseId = OpenSeaClearanceDiagnostics.CurrentCaseId ?? "unspecified";
        if (noFallback && (network.Coastline is null || OpenSeaClearanceConfiguration.Mode != OpenSeaClearanceConfiguration.ModeValue.Enabled))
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
            if (OpenSeaClearanceConfiguration.Mode == OpenSeaClearanceConfiguration.ModeValue.Shadow)
            {
                LogGlobalClearanceShadow(points, protectedLinks, terminalStops ?? [], token);
            }
            var enabled = OpenSeaClearanceConfiguration.Mode == OpenSeaClearanceConfiguration.ModeValue.Enabled;
            var localRefineStarted = Stopwatch.GetTimestamp();
            var improved = new OpenSeaClearanceRefiner(coastline, StrictGeography.Shared).Refine(points, protectedPoints, protectedLinks, token);
            var established = !points.SequenceEqual(improved) && strict && improved.Count > 2
                ? CoastalApproachShortener.ShortenStrict(improved, coastline, protectedPoints, token, offshoreOnly: true)
                : improved;
            var localRefineMilliseconds = Stopwatch.GetElapsedTime(localRefineStarted).TotalMilliseconds;
            var candidate = established;
            var global = enabled ? GlobalLandReference.Shared?.ForSearch() : null;
            var requiresStrictWater = strict || inputs.Any(point => point.IsCoordinateEndpoint);
            var globalRefineMilliseconds = 0d;
            if (enabled && global is null)
            {
                if (noFallback)
                {
                    OpenSeaClearanceDiagnostics.Record("strict-rejected", "index-unavailable", "Enabled mode has no loaded global index.");
                    throw new InvalidOperationException("Global shoreline index unavailable.");
                }
                OpenSeaClearanceDiagnostics.Record("fallback", "index-unavailable", $"case={caseId}");
                Console.Error.WriteLine("OpenSeaClearance mode=Enabled decision=retain-established fallback=index-unavailable");
                points = established;
                distance = GeographicDistance.NauticalMiles(points);
            }
            else
            {
                if (global is not null)
                {
                    if (!points.SequenceEqual(established) &&
                        !IsGloballyLandClear(established, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true))
                    {
                        candidate = points;
                    }
                    // The API owns a full request deadline. Standalone callers may have shorter
                    // cancellation windows and still need time for the final water checks.
                    var elapsed = Stopwatch.GetElapsedTime(started);
                    // Long crossings have many independent coastal windows. Let them use
                    // more of the same eight-second envelope before final validation.
                    const double millisecondsPerNauticalMile = 1;
                    var standaloneLimit = Math.Clamp(distance * millisecondsPerNauticalMile, 3000, 6500);
                    var searchTime = noFallback
                        ? TimeSpan.FromSeconds(60) - elapsed
                        : TimeSpan.FromMilliseconds(Math.Min(standaloneLimit, 8000 - elapsed.TotalMilliseconds));
                    var globalRefineStarted = Stopwatch.GetTimestamp();
                    candidate = new GlobalLandDetourRefiner(global, StrictGeography.Shared, coastline, requiresStrictWater)
                        .Refine(
                            candidate,
                            terminalStops ?? [],
                            protectedLinks,
                            token,
                            protectedPoints,
                            searchTime
                        );
                    var search = global.ForSearch(coastline, requiresStrictWater);
                    if (!IsGloballyLandClear(candidate, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true))
                    {
                        var detoured = new List<GeoPoint> { candidate[0] };
                        foreach (var (start, end) in candidate.Zip(candidate.Skip(1)))
                        {
                            if (!start.IsPortReference && !end.IsPortReference && !IsProtected(start, end, protectedLinks) &&
                                !IsVerifiedFairwayLink(start, end, verifiedFairwayLinks) &&
                                global.Check(start, end, 0, token) == GlobalLandReference.SegmentStatus.LandIntersection)
                            {
                                // Terminal joins still need checked water. Preserve both end points
                                // and try small bends near either end of an obstructed chord.
                                var span = GeographicDistance.Kilometers(start, end);
                                var reverseLeg = GlobalLandDetourRefiner.IsReverse(start, end);
                                foreach (var offset in new[] { -.025, .025, -.05, .05, -.1, .1, -.2, .2, -.5, .5, -1, 1, -2, 2, -4, 4, -8, 8, -12, 12 })
                                {
                                    if (Math.Abs(offset) > span / 2) break;
                                    foreach (var fraction in new[] { .5, .25, .75, .1, .9 })
                                    {
                                        var bend = GlobalLandDetourRefiner.OffshoreOffset(
                                            start,
                                            end,
                                            reverseLeg ? 1 - fraction : fraction,
                                            reverseLeg ? -offset : offset
                                        );
                                        if (!search.IsClear(start, bend, 0, token) || !search.IsClear(bend, end, 0, token)) continue;
                                        detoured.Add(bend);
                                        break;
                                    }
                                    if (detoured[^1] != start) break;
                                }
                                // A narrow channel can require more than one turn between fixed water points.
                                if (noFallback && detoured[^1] == start)
                                {
                                    bool ClearLeg(GeoPoint a, GeoPoint b, CancellationToken ct) =>
                                        search.IsClear(a, b, 0, ct) && coastline.PreservesMappedRestrictions(a, b);
                                    var finder = new CoastalPathFinder(ClearLeg);
                                    var path = finder.TryFindFineShortcut(start, end, span * 2, token);
                                    if (path is not null) detoured.AddRange(path.Skip(1).SkipLast(1));
                                }
                            }
                            detoured.Add(end);
                        }
                        candidate = detoured;
                    }
                    if (!PreservesCheckedWater(established, candidate, coastline, requiresStrictWater, token))
                    {
                        var existing = established.Zip(established.Skip(1)).ToHashSet();
                        var repaired = new List<GeoPoint> { candidate[0] };
                        bool Clear(GeoPoint a, GeoPoint b, CancellationToken ct) =>
                            coastline.CanTravel(a, b) && coastline.PreservesMappedRestrictions(a, b) &&
                            (!requiresStrictWater || StrictGeography.Shared.CanTravel(a, b, ct)) &&
                            search.IsClear(a, b, 0, ct);
                        for (var i = 1; i < candidate.Count; i++)
                        {
                            var a = repaired[^1];
                            var b = candidate[i];
                            if (!a.IsPortReference && !b.IsPortReference && !existing.Contains((a, b)) &&
                                !protectedLinks.Contains((a, b)) && !protectedLinks.Contains((b, a)) && !Clear(a, b, token))
                            {
                                var finder = new CoastalPathFinder(Clear);
                                var path = finder.TryFindFineShortcut(a, b, GeographicDistance.Kilometers(a, b) * 2, token);
                                if (path is null && i + 1 < candidate.Count && !protectedPoints.Contains(b) &&
                                    !b.IsCoordinateEndpoint && !established.Contains(b))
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
                    if (!PreservesCheckedWater(established, candidate, coastline, requiresStrictWater, token))
                    {
                        candidate = ReconnectObstructedLegs(candidate, inputs.ToHashSet(), coastline, search, token);
                    }
                    if (!PreservesEstablishedClearance(established, candidate, coastline, token))
                    {
                        // A global shortcut can remove the only offshore run covered by the local
                        // shoreline. Restore its original span between shared anchors before
                        // trying offsets. The complete route still goes through final validation.
                        if (FindClearanceRun(established, coastline, token) is { } run)
                        {
                            var restored = RestoreClearanceSection(established, candidate, run);
                            if (restored is not null &&
                                PreservesCheckedWater(established, restored, coastline, requiresStrictWater, token) &&
                                PreservesEstablishedClearance(established, restored, coastline, token) &&
                                IsGloballyLandClear(restored, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true))
                            {
                                candidate = restored;
                            }
                        }
                    }
                    if (!PreservesEstablishedClearance(established, candidate, coastline, token))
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
                                var trial = candidate.Take(i).Append(bend).Concat(candidate.Skip(i)).ToArray();
                                if (!PreservesEstablishedClearance(established, trial, coastline, token) ||
                                    !PreservesCheckedWater(established, trial, coastline, requiresStrictWater, token)) continue;
                                candidate = trial;
                                break;
                            }
                            if (PreservesEstablishedClearance(established, candidate, coastline, token)) break;
                        }
                    }
                    if (requireGlobalIndex) candidate = OptionalChannel.RemoveLoops(candidate, protectedPoints);
                    globalRefineMilliseconds = Stopwatch.GetElapsedTime(globalRefineStarted).TotalMilliseconds;
                }

                var globalValidationStarted = Stopwatch.GetTimestamp();
                var globallyClear = !enabled || global is null ||
                    IsGloballyLandClear(candidate, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: noFallback);
                var globalValidationMilliseconds = Stopwatch.GetElapsedTime(globalValidationStarted).TotalMilliseconds;
                var establishedDistance = GeographicDistance.NauticalMiles(established);
                var candidateDistance = GeographicDistance.NauticalMiles(candidate);
                var verifiedFairwayChordCount = CountVerifiedFairwayChords(candidate, verifiedFairwayLinks);
                var verifiedFairwayChordDetail = DescribeVerifiedFairwayChords(candidate, verifiedFairwayLinks);
                var verifiedFairwayDetail = verifiedFairwayChordCount == 0
                    ? "verifiedFairwayChords=0"
                    : $"verifiedFairwayChords={verifiedFairwayChordCount}; verifiedFairwaySources={string.Join(',', verifiedFairwaySources.Order(StringComparer.Ordinal))}; verifiedFairwayLinks={verifiedFairwayChordDetail}";
                // Prefer the validated search input when a proposed shortcut loses checked water.
                if (global is not null && globallyClear && !candidate.SequenceEqual(established) &&
                    (!PreservesCheckedWater(established, candidate, coastline, requiresStrictWater, token) ||
                        !PreservesEstablishedClearance(established, candidate, coastline, token)) &&
                    IsGloballyLandClear(established, protectedLinks, global, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions: true))
                {
                    candidate = established;
                    candidateDistance = establishedDistance;
                }
                var compatible = globallyClear && (!enabled || global is null ||
                    (PreservesCheckedWater(established, candidate, coastline, requiresStrictWater, token) &&
                        PreservesEstablishedClearance(established, candidate, coastline, token)));
                if (compatible)
                {
                    points = candidate;
                    distance = GeographicDistance.NauticalMiles(points);
                    OpenSeaClearanceDiagnostics.Record(
                        candidate.SequenceEqual(established) ? "accepted-unchanged" : "accepted-changed",
                        details: $"indexLoaded={global is not null}; globallyClear={globallyClear}; candidatePoints={candidate.Count}; establishedDistanceNm={establishedDistance:F2}; candidateDistanceNm={candidateDistance:F2}; {verifiedFairwayDetail}; localRefineMs={localRefineMilliseconds:F2}; globalRefineMs={globalRefineMilliseconds:F2}; globalValidationMs={globalValidationMilliseconds:F2}",
                        geometry: candidate
                    );
                    if (enabled && global is not null && !candidate.SequenceEqual(established))
                    {
                        Console.Error.WriteLine($"OpenSeaClearance mode=Enabled case={caseId} decision=accept-global-detour establishedDistanceNm={establishedDistance:F2} candidateDistanceNm={candidateDistance:F2}");
                    }
                }
                else if (noFallback)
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
                    if (warnOnLandIntersection && global is not null && candidate.Count >= 2 && candidateDistance > 0)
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
                else if (global is not null && !candidate.SequenceEqual(improved) &&
                    IsGloballyLandClear(improved, protectedLinks, global, token, terminalStops, verifiedFairwayLinks))
                {
                    points = improved;
                    distance = GeographicDistance.NauticalMiles(points);
                    OpenSeaClearanceDiagnostics.Record("fallback", "post-shortening-land-intersection", $"case={caseId}; points={improved.Count}", improved);
                    Console.Error.WriteLine("OpenSeaClearance mode=Enabled decision=retain-refined fallback=post-shortening-land-intersection");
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
                    Console.Error.WriteLine($"OpenSeaClearance mode=Enabled decision=retain-established fallback={reason} establishedDistanceNm={establishedDistance:F2} candidateDistanceNm={candidateDistance:F2} unresolvedCandidate={issues}");
                    points = established;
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
                if (intersections > 0 || unavailable > 0)
                {
                    OpenSeaClearanceDiagnostics.Record(
                        "unresolved-output",
                        unavailable > 0 ? "missing-coverage" : "land-intersection",
                        $"landIntersections={intersections}; landOverlapKm={overlapKm:F3}; missingCoverage={unavailable}",
                        points
                    );
                    Console.Error.WriteLine($"OpenSeaClearance mode=Enabled decision=retain-established fallback=unresolved-baseline landIntersections={intersections} landOverlapKm={overlapKm:F3} missingCoverage={unavailable}");
                }
            }
        }
        return new RouteCalculation(Array.AsReadOnly(Antimeridian.Unwrap(points)), distance);
    }

    internal static RouteCalculation PublishWarning(
        IReadOnlyList<GeoPoint> candidate, double candidateDistance, string reason, string issues,
        int intersections, int unavailable, CancellationToken token
    ) {
        // Testing mode exposes the indexed candidate without certifying it as checked water.
        token.ThrowIfCancellationRequested();
        OpenSeaClearanceDiagnostics.Record("indexed-warning", reason, issues, candidate);
        Console.Error.WriteLine($"OpenSeaClearance decision=accept-indexed-with-warning reason={reason} intersections={intersections} unavailable={unavailable}");
        return new RouteCalculation(Array.AsReadOnly(Antimeridian.Unwrap(candidate)), candidateDistance) { ValidationUncertain = true };
    }

    internal static void LogGlobalClearanceShadow(
        IReadOnlyList<GeoPoint> points,
        IReadOnlySet<(GeoPoint, GeoPoint)> protectedLinks,
        IReadOnlyList<GeoPoint> terminalStops,
        CancellationToken token
    ) {
        var started = Stopwatch.GetTimestamp();
        var reference = GlobalLandReference.Shared;
        if (reference is null)
        {
            Console.Error.WriteLine($"OpenSeaClearance mode=Shadow decision=unavailable fallback=index-missing chords={Math.Max(0, points.Count - 1)} elapsedMs={Stopwatch.GetElapsedTime(started).TotalMilliseconds}");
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
        Console.Error.WriteLine($"OpenSeaClearance mode=Shadow decision=observe landIntersections={intersections} landOverlapKm={overlapKilometers:F3} clearanceDeficient={deficient} coveredClear={clear} missingCoverage={unavailable} fallback={fallback} elapsedMs={Stopwatch.GetElapsedTime(started).TotalMilliseconds}");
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
        var check = CountGlobalLandViolations(points, protectedLinks, reference, token, terminalStops, verifiedFairwayLinks, includeProtectedTransitions);
        return check.Intersections == 0 && check.Unavailable == 0;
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

    internal static bool PreservesCheckedWater(
        IReadOnlyList<GeoPoint> baseline,
        IReadOnlyList<GeoPoint> candidate,
        Coastline coastline,
        bool strict,
        CancellationToken token
    ) {
        var existing = baseline.Zip(baseline.Skip(1)).ToHashSet();
        foreach (var (start, end) in candidate.Zip(candidate.Skip(1)))
        {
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

    private static bool PreservesEstablishedClearance(
        IReadOnlyList<GeoPoint> baseline,
        IReadOnlyList<GeoPoint> candidate,
        Coastline coastline,
        CancellationToken token
    ) {
        return baseline.SequenceEqual(candidate) || FindClearanceRun(baseline, coastline, token) is null ||
            FindClearanceRun(candidate, coastline, token) is not null;
    }

    internal static (int Start, int End)? FindClearanceRun(
        IReadOnlyList<GeoPoint> points,
        Coastline coastline,
        CancellationToken token
    ) {
        var target = StrictGeography.PreferredOffshoreClearanceKilometers;
        var first = 0;
        var distance = 0d;
        for (var i = 1; i < points.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var start = points[i - 1];
            var end = points[i];
            if (start.IsPortReference || end.IsPortReference || !coastline.HasShortcutCoverage(start, end) ||
                !coastline.HasReferenceClearance(start, end, target))
            {
                distance = 0;
                first = i;
                continue;
            }
            distance += GeographicDistance.Kilometers(start, end);
            if (distance >= target) return (first, i);
        }
        return null;
    }

    private static bool IsTerminalTransition(GeoPoint start, GeoPoint end, IReadOnlyList<GeoPoint>? terminals) =>
        terminals?.Any(
            terminal => GeographicDistance.Kilometers(terminal, start) < StrictGeography.PreferredOffshoreClearanceKilometers &&
                GeographicDistance.Kilometers(terminal, end) < StrictGeography.PreferredOffshoreClearanceKilometers
        ) == true;
    // Keep long direct routes on the checked longitude/latitude line, with short spherical distance segments.
    private static GeoPoint[] SubdivideDirectRoute(IReadOnlyList<GeoPoint> inputs)
    {
        const double maximumSegmentDegrees = 5;
        var unwrapped = Antimeridian.Unwrap(inputs);
        var start = unwrapped[0];
        var end = unwrapped[^1];
        var latitudeDelta = end.Latitude - start.Latitude;
        var longitudeDelta = end.Longitude - start.Longitude;
        var count = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(latitudeDelta), Math.Abs(longitudeDelta)) / maximumSegmentDegrees));
        var points = new GeoPoint[count + 1];
        points[0] = start;
        points[^1] = end;
        for (var index = 1; index < count; index++)
        {
            var ratio = (double)index / count;
            points[index] = new GeoPoint(start.Latitude + latitudeDelta * ratio, start.Longitude + longitudeDelta * ratio);
        }
        return points;
    }
}
