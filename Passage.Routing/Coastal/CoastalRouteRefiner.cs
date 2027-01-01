using Passage.Routing.Algorithms;
using Passage.Routing.Approaches;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;

namespace Passage.Routing.Coastal;

// Connects actual ports and replaces unsafe network chords with checked coastal detours.
internal sealed class CoastalRouteRefiner(
    Coastline coastline,
    Action<CancellationTokenSource, TimeSpan>? scheduleAttachment = null,
    IReadOnlySet<GeoPoint>? passageWaypoints = null
)
{
    private bool Mandatory(GeoPoint point) =>
        PortApproachCatalog.IsApproachWaypoint(point) ||
        (passageWaypoints?.Contains(point) == true && coastline.IsWater(point));

    internal const double MaximumImplicitPortAnchorKilometers = 5;

    internal IReadOnlyList<GeoPoint> Refine(IReadOnlyList<GeoPoint> network, GeoPoint start, GeoPoint end, CancellationToken token, bool startIsCoordinate = false, bool endIsCoordinate = false)
    {
        // Anchor local grids consistently so reversing a voyage does not change its coastal distance.
        if (start.Latitude > end.Latitude || (start.Latitude == end.Latitude && start.Longitude > end.Longitude))
        {
            return Refine(network.Reverse().ToArray(), end, start, token, endIsCoordinate, startIsCoordinate).Reverse().ToArray();
        }
        var canRetry = !startIsCoordinate && !endIsCoordinate &&
            network.Any(point => !Mandatory(point));
        // A graph attachment can lead into a disconnected inlet. When a mapped guide
        // exists, try the checked regional connection before exhausting the local grid.
        using var attachment = canRetry && (PortApproachCatalog.HarbourApproach(start) is not null ||
            PortApproachCatalog.HarbourApproach(end) is not null)
            ? CancellationTokenSource.CreateLinkedTokenSource(token)
            : null;
        void Schedule(CancellationTokenSource source, TimeSpan window)
        {
            if (scheduleAttachment is null) source.CancelAfter(window);
            else scheduleAttachment(source, window);
        }
        if (attachment is not null) Schedule(attachment, TimeSpan.FromSeconds(3));
        try
        {
            return RefineCore(network, start, end, token, startIsCoordinate, endIsCoordinate, attachment: attachment);
        }
        catch (OperationCanceledException) when (attachment?.IsCancellationRequested == true && !token.IsCancellationRequested)
        {
            try
            {
                // On an ocean voyage the two local guides can be on opposite sides
                // of a continent. A regional retry must leave time to finish the trunk.
                using var regional = CancellationTokenSource.CreateLinkedTokenSource(token);
                Schedule(regional, TimeSpan.FromSeconds(2));
                return ConnectGuides(network, start, end, regional.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                return RefineCore(network, start, end, token, false, false);
            }
            catch (MaritimeRouteUnavailableException)
            {
                // A slow network path may be the only way through. Retain the caller's deadline.
                return RefineCore(network, start, end, token, false, false);
            }
        }
        catch (MaritimeRouteUnavailableException exception) when (canRetry && exception.Reason == MaritimeRouteFailure.NoPath)
        {
            return ConnectGuides(network, start, end, token);
        }
        catch (MaritimeRouteUnavailableException exception) when (
            exception.Reason == MaritimeRouteFailure.NoPath &&
            ((!startIsCoordinate && !coastline.IsWater(start)) || (!endIsCoordinate && !coastline.IsWater(end)))
        )
        {
            // A nearby mapped-water sliver can be disconnected from the sea. Retry on the
            // global shoreline; the new approach still requires every water segment to clear land.
            return RefineCore(network, start, end, token, startIsCoordinate, endIsCoordinate, shorelineOnly: true);
        }
    }

    private IReadOnlyList<GeoPoint> ConnectGuides(IReadOnlyList<GeoPoint> network, GeoPoint start, GeoPoint end, CancellationToken token)
    {
        var guides = network.Where(Mandatory).ToArray();
        return RefineCore(guides, start, end, token, false, false, regional: true);
    }

    // A standalone terminal guide can end beside a river already used by the other port.
    // Keep the full terminal guide and join only the main channel beyond the other branch.
    internal IReadOnlyList<GeoPoint>? JoinRiver(
        GeoPoint terminal,
        GeoPoint riverPort,
        IReadOnlyList<GeoPoint> approach,
        IReadOnlyList<GeoPoint> riverGuide,
        CancellationToken token
    ) {
        if (PortApproachCatalog.MainChannel(terminal) is not null ||
            PortApproachCatalog.MainChannel(riverPort) is not { } channel ||
            OpenSeaClearanceConfiguration.Mode == OpenSeaClearanceConfiguration.ModeValue.Off)
        {
            return null;
        }

        var exit = approach[^1];
        var junction = channel.MinBy(point => GeographicDistance.Kilometers(exit, point));
        if (junction is null || GeographicDistance.Kilometers(exit, junction) > MaximumImplicitPortAnchorKilometers ||
            !coastline.CanTravel(exit, junction) || !coastline.PreservesMappedRestrictions(exit, junction) ||
            !StrictGeography.Shared.CanTravel(exit, junction, token) ||
            OpenSeaClearanceConfiguration.RoutingIndex?.IsClear(exit, junction, 0, token) != true)
        {
            return null;
        }

        return approach.Concat(riverGuide.TakeWhile(point => point != junction).Append(junction).Reverse()).ToArray();
    }

    private IReadOnlyList<GeoPoint> RefineCore(IReadOnlyList<GeoPoint> network, GeoPoint start, GeoPoint end, CancellationToken token, bool startIsCoordinate, bool endIsCoordinate, bool shorelineOnly = false, bool regional = false, CancellationTokenSource? attachment = null)
    {
        var callerToken = token;
        token = attachment?.Token ?? token;
        var pathfinder = new CoastalPathFinder(coastline);
        if ((startIsCoordinate && !coastline.IsWater(start)) || (endIsCoordinate && !coastline.IsWater(end)))
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
        }
        // Only directory references can enter anchoring; coordinate selections remain exact even if masks disagree.
        var startApproach = startIsCoordinate ? PortApproachCatalog.ExactApproach(start) : PortApproachCatalog.GuideForNetwork(start, end, network);
        var endApproach = endIsCoordinate ? PortApproachCatalog.ExactApproach(end) : PortApproachCatalog.GuideForNetwork(end, start, network);
        // Mapped river junctions are waterway attachments, not necessarily the
        // water positions selected by the caller. Retain the original berth when a
        // fully checked connector reaches the guide without relocating a GPS fix.
        IReadOnlyList<GeoPoint>? WithBerth(GeoPoint pin, IReadOnlyList<GeoPoint>? guide)
        {
            // Legacy directory aliases identify the port, even when the old marker
            // lies in open water. Keep the reviewed guide entrance in that case.
            if (guide is not { Count: > 0 } || pin == guide[0] ||
                !PortDirectory.IsWaterAnchor(pin) ||
                PortApproachCatalog.VerifiedFairway(pin) is not null ||
                OpenSeaClearanceConfiguration.Reference?.ForSearch(coastline, strict: true) is not { } chart ||
                !StrictGeography.Shared.CanTravel(pin, pin, token) || !coastline.IsWater(pin)) return guide;

            bool Navigable(GeoPoint a, GeoPoint b, CancellationToken ct) =>
                chart.IsClear(a, b, 0, ct) && coastline.PreservesMappedRestrictions(a, b);

            var nearest = guide.Select((point, index) => (point, index, distance: GeographicDistance.Kilometers(pin, point)))
                .Where(item => item.distance <= MaximumImplicitPortAnchorKilometers)
                .OrderBy(item => item.distance).ToArray();
            foreach (var join in nearest)
            {
                if (!Navigable(pin, join.point, token)) continue;
                return guide.Skip(join.index).Prepend(pin).ToArray();
            }
            if (nearest.Length == 0) return guide;
            var first = nearest[0];
            var connection = CheckedHarbourJoin.Find(pin, first.point, Navigable, token);
            return connection is null ? guide : connection.Concat(guide.Skip(first.index + 1)).ToArray();
        }

        if (!startIsCoordinate && !endIsCoordinate)
        {
            startApproach = WithBerth(start, startApproach);
            endApproach = WithBerth(end, endApproach);
        }
        var startMerged = false;
        var endMerged = false;
        var waterStart = startIsCoordinate ? start : startApproach?[0] ?? ResolveTerminal(start, shorelineOnly, regional, token, endIsCoordinate, out startMerged);
        var waterEnd = endIsCoordinate ? end : endApproach?[0] ?? ResolveTerminal(end, shorelineOnly, regional, token, startIsCoordinate, out endMerged);
        // A tile seam used to exhaust the attachment window during the merge.
        // Prefer the same checked regional exit independently of processor speed.
        if (attachment is not null && (startMerged || endMerged))
        {
            try
            {
                return ConnectGuides(network, start, end, callerToken);
            }
            catch (MaritimeRouteUnavailableException)
            {
                // The graph attachment may be the only valid connection.
                token = callerToken;
            }
        }
        if (startIsCoordinate || endIsCoordinate)
        {
            ValidateStrictTerminal(start, waterStart, startApproach);
            ValidateStrictTerminal(end, waterEnd, endApproach);
        }
        var points = new List<GeoPoint>();
        if (waterStart != start)
        {
            points.Add(start with { IsPortReference = true });
        }
        points.Add(waterStart);
        var waypoints = startIsCoordinate || endIsCoordinate
            ? network
            : ApplyPortApproaches(network, start, end);
        // Ports on the same river use the intervening reach without heading out to the sea first.
        var sharedApproach = startIsCoordinate || endIsCoordinate ? null : PortApproachCatalog.SharedHarbourApproach(start, end);
        if (!startIsCoordinate && !endIsCoordinate && sharedApproach is null &&
            startApproach is { Count: > 0 } && endApproach is { Count: > 0 })
        {
            sharedApproach = JoinRiver(start, end, startApproach, endApproach, token)
                ?? JoinRiver(end, start, endApproach, startApproach, token)?.Reverse().ToArray();
        }
        // A stop without its own guide can meet a mapped channel before the offshore
        // gateway. Use its resolved water location and retain both sourced guides.
        if (startApproach is null && endApproach is not null)
        {
            sharedApproach = JoinChannel(waterStart, end, endApproach, startIsCoordinate, token);
        }
        else if (endApproach is null && startApproach is not null)
        {
            sharedApproach = JoinChannel(waterEnd, start, startApproach, endIsCoordinate, token)?.Reverse().ToArray();
        }
        var approach = sharedApproach ?? (startApproach ?? []).Concat(waypoints).Concat((endApproach ?? []).Reverse());
        var chain = approach.Append(waterEnd).ToArray();
        // The last offshore turn can round a headland before the attachment.
        // A clear return chord must not remove the turn or its screened detour.
        var protectedPoints = passageWaypoints;
        if (startApproach is null && endApproach is null && network.Count >= 3)
        {
            var turn = network[^2];
            var prior = network[^3];
            var next = network[^1];
            if (coastline.IsWater(turn) &&
                GeographicDistance.Kilometers(turn, prior) > GeographicDistance.Kilometers(prior, next) &&
                !coastline.CanTravel(prior, turn))
                protectedPoints = new HashSet<GeoPoint>(passageWaypoints ?? new HashSet<GeoPoint>()) { turn };
        }
        for (var index = 0; index < chain.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var point = chain[index];
            // Approximate network vertices may lie on land; bridge to the next water vertex via a checked detour.
            if (point == points[^1])
            {
                continue;
            }
            if (!coastline.IsWater(point))
            {
                if (Mandatory(point))
                {
                    var failure = new MaritimeRouteUnavailableException(MaritimeRouteFailure.NoPath);
                    failure.Data["ApproachFrom"] = points[^1];
                    failure.Data["ApproachTo"] = point;
                    throw failure;
                }
                continue;
            }
            try
            {
                // Detour around harbour structures without dropping either saved waypoint.
                var from = points[^1];
                var local = coastline.PreservesMappedStructures(from, point)
                    ? null
                    : pathfinder.TryFindFineShortcut(from, point, GeographicDistance.Kilometers(from, point) * 2, token);
                // An approximate offshore vertex can fall in an isolated pocket of
                // water. Rejoin ahead of it only over a checked connection. Keep
                // terminal points, mapped approaches and coordinate stops mandatory.
                if (local is null && !startIsCoordinate && !endIsCoordinate && !regional &&
                    index + 1 < chain.Length && !Mandatory(point) && protectedPoints?.Contains(point) != true &&
                    !coastline.CanTravel(from, point))
                {
                    for (var lookahead = index + 1; lookahead < Math.Min(chain.Length, index + 7); lookahead++)
                    {
                        token.ThrowIfCancellationRequested();
                        var target = chain[lookahead];
                        if (coastline.CanTravel(from, target))
                        {
                            local = new[] { from, target };
                            index = lookahead;
                            break;
                        }
                        if (Mandatory(target)) break;
                    }
                }
                if (local is null && !startIsCoordinate && !endIsCoordinate && !regional &&
                    (index + 1 == chain.Length || Mandatory(point)) &&
                    !coastline.CanTravel(from, point) && GeographicDistance.Kilometers(from, point) > 15)
                {
                    var left = Math.Max(points[0].IsPortReference ? 1 : 0, points.Count - 6);
                    for (var k = points.Count - 1; k >= left; k--)
                    {
                        if (Mandatory(points[k]))
                        {
                            left = k;
                            break;
                        }
                    }
                    using var rejoin = CancellationTokenSource.CreateLinkedTokenSource(token);
                    rejoin.CancelAfter(TimeSpan.FromMilliseconds(3200));
                    try
                    {
                        for (var k = left; k < points.Count - 1; k++)
                        {
                            if (GeographicDistance.Kilometers(points[k], point) > 500) continue;
                            var alternative = pathfinder.TryFindOffshoreShortcut(points[k], point, rejoin.Token);
                            if (alternative is null) continue;
                            points.RemoveRange(k + 1, points.Count - k - 1);
                            local = alternative;
                            break;
                        }
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    {
                        // Retain the original attachment if no validated crossing was found.
                    }
                }
                var leg = local ?? (regional && !coastline.CanTravel(points[^1], point)
                    ? pathfinder.TryRegionalPassage(points[^1], point, token) ?? pathfinder.Find(points[^1], point, token)
                    : pathfinder.Find(points[^1], point, token));
                points.AddRange(leg.Skip(1));
            }
            catch (MaritimeRouteUnavailableException exception)
            {
                exception.Data["ApproachFrom"] = points[^1];
                exception.Data["ApproachTo"] = point;
                throw;
            }
        }
        RequireWaterArrival(points, waterEnd);
        if (waterEnd != end)
        {
            points.Add(end with { IsPortReference = true });
        }
        return startIsCoordinate || endIsCoordinate ? points : CoastalApproachShortener.Shorten(points, coastline, token, protectedPoints);
    }

    internal static void RequireWaterArrival(IReadOnlyList<GeoPoint> points, GeoPoint waterEnd)
    {
        if (points[^1] != waterEnd)
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.NoPath);
        }
    }

    internal IReadOnlyList<GeoPoint>? JoinChannel(GeoPoint coordinate, GeoPoint port, IReadOnlyList<GeoPoint> guide, bool exact, CancellationToken token)
    {
        var channel = PortApproachCatalog.MainChannel(port);
        if (channel is null)
        {
            // A stop alongside a long guide edge can otherwise double back via its
            // offshore end. Retain the entire inbound guide up to the checked join.
            // On long straight fairways allow a lateral join up to 2% of the
            // segment (at most 1 km). Check the approach as well as the final spur.
            const double maximumOffsetKilometers = 1;
            var best = maximumOffsetKilometers;
            IReadOnlyList<GeoPoint>? prefix = null;
            for (var i = 1; i < guide.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var projection = GeographicDistance.ClosestPointOnSegment(coordinate, guide[i - 1], guide[i]);
                var offset = GeographicDistance.Kilometers(coordinate, projection);
                var legLength = GeographicDistance.Kilometers(guide[i - 1], guide[i]);
                if (offset >= best || offset > Math.Max(0.25, legLength * 0.02) ||
                    projection == guide[i] || projection == guide[i - 1] ||
                    !coastline.CanTravel(guide[i - 1], projection) ||
                    !coastline.PreservesMappedRestrictions(guide[i - 1], projection) ||
                    !StrictGeography.Shared.CanTravel(guide[i - 1], projection, token) ||
                    OpenSeaClearanceConfiguration.RoutingIndex?.IsClear(guide[i - 1], projection, 0, token) != true ||
                    !coastline.CanTravel(coordinate, projection) ||
                    !coastline.PreservesMappedRestrictions(coordinate, projection) ||
                    !StrictGeography.Shared.CanTravel(coordinate, projection, token) ||
                    OpenSeaClearanceConfiguration.RoutingIndex?.IsClear(coordinate, projection, 0, token) != true)
                {
                    continue;
                }
                best = offset;
                prefix = guide.Take(i).Append(projection).Reverse().ToArray();
            }
            // A GPS stop near the gateway can require a reversal at the graph
            // gateway. Keep every guide point and check the entire link to the exact stop.
            if (prefix is null && exact && guide.Count > 0)
            {
                var exit = guide[^1];
                var gateway = PortApproachCatalog.NetworkApproach(port);
                var attachment = GeographicDistance.Kilometers(exit, gateway);
                if (gateway != exit && GeographicDistance.ClosestPointOnSegment(coordinate, exit, gateway) == gateway &&
                    GeographicDistance.Kilometers(coordinate, gateway) < attachment &&
                    coastline.CanTravel(exit, coordinate) && coastline.PreservesMappedRestrictions(exit, coordinate) &&
                    StrictGeography.Shared.CanTravel(exit, coordinate, token) &&
                    OpenSeaClearanceConfiguration.RoutingIndex?.IsClear(exit, coordinate, 0, token) == true)
                {
                    return guide.Reverse().ToArray();
                }
            }
            return prefix;
        }
        var junction = channel.MinBy(point => GeographicDistance.Kilometers(coordinate, point));
        if (junction is null || GeographicDistance.Kilometers(coordinate, junction) > MaximumImplicitPortAnchorKilometers ||
            !coastline.CanTravel(coordinate, junction) || !coastline.PreservesMappedRestrictions(coordinate, junction) ||
            !StrictGeography.Shared.CanTravel(coordinate, junction, token) ||
            OpenSeaClearanceConfiguration.RoutingIndex?.IsClear(coordinate, junction, 0, token) != true)
        {
            return null;
        }

        return guide.TakeWhile(point => point != junction).Append(junction).Reverse().ToArray();
    }

    private GeoPoint ResolveTerminal(GeoPoint marker, bool shorelineOnly, bool regional, CancellationToken token, bool strict, out bool neededMerge)
    {
        neededMerge = false;
        // A coarse water cell can contain a quay or a tidal sliver in the detailed index.
        // Check the named stop before a blocked attachment consumes the offshore search.
        var reference = OpenSeaClearanceConfiguration.Reference?.ForSearch();
        bool Usable(GeoPoint point) =>
            (reference is null || reference.IsClear(point, point, 0, token)) &&
            (!strict || StrictGeography.Shared.CanTravel(point, point, token));
        if (coastline.IsWater(marker) && Usable(marker)) return marker;
        if (!regional && !coastline.IsWater(marker))
        {
            var anchor = coastline.ResolvePort(marker, shorelineOnly, out neededMerge);
            if (GeographicDistance.Kilometers(marker, anchor) <= MaximumImplicitPortAnchorKilometers && Usable(anchor)) return anchor;
        }
        // A directory pin on a quay can lie beside an isolated basin or a tiled shoreline seam.
        // Use a nearby water point with a checked exit. The directory pin remains a reference.
        foreach (var radius in new[] { 0.1, 0.25, 0.5, 1, 2, 3, 4, 5 })
        {
            token.ThrowIfCancellationRequested();
            for (var bearing = 0; bearing < 32; bearing++)
            {
                var angle = bearing * Math.PI / 16;
                GeoPoint Offset(double km) => new(
                    marker.Latitude + km * Math.Cos(angle) / 111.32,
                    Antimeridian.Normalize(marker.Longitude + km * Math.Sin(angle) / (111.32 * Math.Cos(marker.Latitude * Math.PI / 180)))
                );
                var candidate = Offset(radius);
                if (!coastline.IsWater(candidate) || !Usable(candidate) || !coastline.CanTravel(candidate, Offset(radius + 2)))
                {
                    continue;
                }
                // A narrow disconnected channel can look open along its own axis.
                // On retry require a grid-sized lateral exit as well.
                var lateral = new GeoPoint(
                    candidate.Latitude + Math.Sin(angle) * 0.01,
                    Antimeridian.Normalize(candidate.Longitude - Math.Cos(angle) * 0.01 / Math.Cos(candidate.Latitude * Math.PI / 180))
                );
                if ((!regional || coastline.CanTravel(candidate, lateral)) &&
                    (reference is null || reference.IsClear(candidate, Offset(radius + 2), 0, token)))
                {
                    return candidate;
                }
            }
        }
        if (!strict)
        {
            var fallback = coastline.ResolvePort(marker, shorelineOnly, out neededMerge);
            if (GeographicDistance.Kilometers(marker, fallback) <= MaximumImplicitPortAnchorKilometers)
                return fallback;
        }
        throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
    }

    private IEnumerable<GeoPoint> ApplyPortApproaches(IEnumerable<GeoPoint> waypoints, GeoPoint start, GeoPoint end)
    {
        if (PortApproachCatalog.AdditionalWaypoint(start) is { } departure && coastline.IsWater(departure))
        {
            waypoints = waypoints.Prepend(departure);
        }
        if (PortApproachCatalog.AdditionalWaypoint(end) is { } arrival && coastline.IsWater(arrival))
        {
            waypoints = waypoints.Append(arrival);
        }
        return waypoints;
    }

    internal static void ValidateStrictTerminal(GeoPoint endpoint, GeoPoint anchor, IReadOnlyList<GeoPoint>? approach)
    {
        // Distant generic snaps lack the sourced terminal identity carried by explicit harbour guides.
        if ((approach is null && GeographicDistance.Kilometers(endpoint, anchor) > MaximumImplicitPortAnchorKilometers) ||
            StrictGeography.Shared.ClassifyExact(anchor) != GeographicPlacement.Water)
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
        }
    }
}
