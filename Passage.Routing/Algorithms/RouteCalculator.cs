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
    // Services supply a stable policy. Direct algorithm tests can exercise process defaults independently.
    internal OpenSeaClearanceConfiguration.Policy? Policy { get; init; }

    internal bool CompareAlternativeRoutes { get; init; }

    internal Lazy<StrictGeography> Geography { get; init; } = new(() => StrictGeography.Shared);

    internal RouteFinalizer Finalizer => new(network, requireGlobalIndex, warnOnLandIntersection,
        Policy?.RequireGlobalRoute ?? OpenSeaClearanceConfiguration.RequiresCheckedResult(requireGlobalIndex), Geography.Value);

    internal RouteCalculation Calculate(IReadOnlyList<ResolvedRouteStop> stops, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var context = OpenSeaClearanceConfiguration.Apply(Policy ?? OpenSeaClearanceConfiguration.Policy.Capture(requireGlobalIndex));
        // Cold loading shared geography is not part of the per-voyage refinement budget.
        _ = Geography.Value;
        var started = Stopwatch.GetTimestamp();
        var selected = RoutePublication.Select(
            () => SelectPath((token, bypass, found) => CalculatePath(stops, started, token, bypass, found), started, cancellationToken),
            cancellationToken);
        if (selected.PublicStatus == RouteValidationStatus.IndexedClear && stops.Count == 2 && stops.All(stop => !stop.IsCoordinate) && network.Coastline is { } coast)
        {
            selected = ShorelineAdjustment.Improve(selected, coast, Geography.Value, cancellationToken);
            selected = RemoveImmediateReturns(selected);
        }
        if (OpenSeaClearanceConfiguration.Mode == OpenSeaClearanceConfiguration.ModeValue.Shadow)
        {
            RoutePublication.Observe(token =>
                RouteFinalizer.LogGlobalClearanceShadow(selected.Points, new HashSet<(GeoPoint, GeoPoint)>(),
                    stops.Where(stop => !stop.IsCoordinate).Select(stop => stop.Position).ToArray(), token),
                cancellationToken, TimeSpan.FromSeconds(1));
        }
        return RoutePublication.Publish(selected, cancellationToken);
    }

    // A repaired join may return to its exact starting vertex after longitude
    // unwrapping. Removing A-B-A leaves both adjacent validated edges intact.
    private RouteCalculation RemoveImmediateReturns(RouteCalculation route)
    {
        var points = route.Points;
        List<GeoPoint>? shortened = null;
        for (var i = 2; i < points.Count; i++)
        {
            var point = points[i];
            var path = shortened ?? points;
            var count = shortened?.Count ?? i;
            if (count >= 2 && path[count - 2] == point && !point.IsPortReference &&
                path[count - 1] is { IsPortReference: false, IsCoordinateEndpoint: false } turn &&
                !network.PassageWaypoints.Contains(turn) && !PortApproachCatalog.IsApproachWaypoint(turn))
            {
                shortened ??= points.Take(i).ToList();
                shortened.RemoveAt(count - 1);
                continue;
            }
            shortened?.Add(point);
        }
        if (shortened is null || WaterRouteGeometry.Points(shortened).Count < 2) return route;
        return route with
        {
            Points = shortened.AsReadOnly(),
            DistanceNauticalMiles = GeographicDistance.NauticalMiles(WaterRouteGeometry.Points(shortened))
        };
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
        if (!CompareAlternativeRoutes || raw is null) return original;
        // An optional comparison must not consume the API deadline after a route is available.
        var remaining = TimeSpan.FromSeconds(16) - Stopwatch.GetElapsedTime(started);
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
        catch (OperationCanceledException) when (comparison.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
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
        var geography = Geography.Value;
        foreach (var stop in stops.Where(stop => stop.IsCoordinate))
        {
            geography.ValidateCoordinateEndpoint(stop.Position, cancellationToken);
        }
        var strict = stops.Any(stop => stop.IsCoordinate);
        var inputs = stops.Select(stop => stop.Position).ToArray();
        var terminalStops = stops.Where(stop => !stop.IsCoordinate).Select(stop => stop.Position).ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        // An exact, strictly checked offshore chord is a complete candidate; network attachment
        // must not introduce a failing detour where no detour is needed.
        if (inputs.Length == 2 && stops[0].IsCoordinate && stops[1].IsCoordinate &&
            geography.CanTravel(inputs[0], inputs[1], cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var direct = DirectRouteGeometry.SubdivideDirectRoute(inputs);
            var directDistance = GeographicDistance.NauticalMiles(direct);
            if (directDistance > 0 && (direct.Length == 2 || Enumerable.Range(1, direct.Length - 1)
                .All(index => geography.CanTravel(direct[index - 1], direct[index], cancellationToken))))
            {
                return Finalizer.Complete(direct, directDistance, inputs, started, cancellationToken, strict: true, terminalStops);
            }
        }
        // A GPS stop can be on the approach itself or just beyond its last turn.
        // Keep exact positions and require the same checks as the local coordinate search.
        if (strict && stops.Count == 2 && stops[0].IsCoordinate != stops[1].IsCoordinate &&
            network.Coastline is { } coast && OpenSeaClearanceConfiguration.RoutingIndex is { } index)
        {
            var reverse = stops[0].IsCoordinate;
            var terminal = reverse ? inputs[1] : inputs[0];
            var gps = reverse ? inputs[0] : inputs[1];
            // A local GPS shortcut can skip required bends in a verified fairway.
            // Leave those approaches to the graph and its protected links.
            if (PortApproachCatalog.VerifiedFairway(terminal) is null &&
                PortApproachCatalog.ApproachToCoordinate(terminal, gps) is { Count: > 1 } guide &&
                (guide[0] == terminal ||
                    (GeographicDistance.Kilometers(terminal, guide[0]) <= CoastalRouteRefiner.MaximumImplicitPortAnchorKilometers &&
                     index.Check(terminal, terminal, 0, cancellationToken) == GlobalLandReference.SegmentStatus.LandIntersection &&
                     coast.IsWater(guide[0]) && geography.CanTravel(guide[0], guide[0], cancellationToken))) &&
                GeographicDistance.Kilometers(guide[^1], gps) <= 60)
            {
                var finder = new CoastalPathFinder(index.ForSearch(coast, strict: true));
                if (finder.TryFollowApproach(guide, gps, cancellationToken) is { } path)
                {
                    if (terminal != guide[0]) path.Insert(0, terminal with { IsPortReference = true });
                    if (reverse) path.Reverse();
                    return Finalizer.Complete(path, GeographicDistance.NauticalMiles(path), inputs, started,
                        cancellationToken, strict: true, terminalStops);
                }
            }
        }
        // Keep the exact directory position when a local water path reaches it.
        // Retain the ordinary graph search for remote, inland or disconnected terminals.
        if (strict && inputs.Length == 2 &&
            requireGlobalIndex && network.Coastline is { } localCoast && OpenSeaClearanceConfiguration.Reference is { } reference &&
            GeographicDistance.Kilometers(inputs[0], inputs[1]) is > 0 and <= 12 &&
            PortApproachCatalog.VerifiedFairway(stops[0].IsCoordinate ? inputs[1] : inputs[0]) is null)
        {
            var port = stops[0].IsCoordinate ? inputs[1] : inputs[0];
            var coordinate = stops[0].IsCoordinate ? inputs[0] : inputs[1];
            // Only a named terminal may use its catalogued berth. Keep the reference link
            // outside the checked water path and never snap either end of a GPS-only leg.
            var checkedWater = reference.ForSearch(localCoast, strict: true);
            var anchor = port;
            if (stops[0].IsCoordinate != stops[1].IsCoordinate &&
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
                    var route = stops[0].IsCoordinate ? leg.Reverse().ToArray() : leg;
                    return Finalizer.Complete(route, GeographicDistance.NauticalMiles(route), inputs, started, cancellationToken, strict: true, terminalStops);
                }
            }
        }
        var (snapped, attachments) = RouteAttachments.Resolve(stops, inputs, network, cancellationToken);
        var legs = new RouteLegResolver(network, requireGlobalIndex && stops.Count == 2, started);
        var combined = new List<GeoPoint>();
        double distance = 0;
        for (var i = 1; i < snapped.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var leg = legs.Resolve(stops[i - 1], stops[i], snapped[i - 1], snapped[i],
                attachments?[i - 1], attachments?[i], bypass, found, cancellationToken);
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
                    !geography.CanTravel(combined[i - 1], combined[i], cancellationToken))
                {
                    if (inputs.Length == 2)
                    {
                        // Run mixed repairs from the coordinate toward the port in either direction.
                        var reverse = !stops[0].IsCoordinate;
                        var candidate = reverse ? combined.AsEnumerable().Reverse().ToArray() : (IReadOnlyList<GeoPoint>)combined;
                        IReadOnlyList<GeoPoint> repaired;
                        try
                        {
                            repaired = StrictCoordinateRouteRefiner.Refine(candidate, cancellationToken, started);
                        }
                        catch (MaritimeRouteUnavailableException error) when (warnOnLandIntersection && error.Reason == MaritimeRouteFailure.ValidationUncertain)
                        {
                            // Still run the global indexed search on the connected network path.
                            return Finalizer.Complete(combined, distance, inputs, started, cancellationToken, strict: true, terminalStops) with { ValidationUncertain = true };
                        }
                        if (reverse)
                        {
                            repaired = repaired.Reverse().ToArray();
                        }
                        // The repair has already separated any schematic reference from the checked route.
                        var shortened = ShortenCheckedRoute(repaired, inputs, started, cancellationToken);
                        return Finalizer.Complete(shortened, GeographicDistance.NauticalMiles(shortened), inputs, started, cancellationToken, strict: true, terminalStops);
                    }
                    throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
                }
            }
        }
        if (strict)
        {
            var shortened = ShortenCheckedRoute(combined, inputs, started, cancellationToken);
            return Finalizer.Complete(shortened, GeographicDistance.NauticalMiles(shortened), inputs, started, cancellationToken, strict: true, terminalStops);
        }
        return Finalizer.Complete(combined, distance, inputs, started, cancellationToken, terminalStops: terminalStops);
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

}
