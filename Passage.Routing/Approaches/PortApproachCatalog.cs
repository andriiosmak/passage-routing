using System.Collections.Frozen;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;

namespace Passage.Routing.Approaches;

// Indexes the country-independent approach definitions by alias, terminal identifier and waypoint.
internal static class PortApproachCatalog
{
    private static readonly PortApproachDefinition[] Definitions = CountryApproachLoader.Load().ToArray();

    private static readonly IReadOnlyDictionary<GeoPoint, PortApproachDefinition> HarbourApproaches = Definitions
        .SelectMany(
            definition => definition.Aliases
                .Concat(definition.Guide?.Take(1) ?? [])
                .Distinct()
                .Select(alias => (alias, definition))
        )
        .ToDictionary(entry => entry.alias, entry => entry.definition);

    internal static IEnumerable<IReadOnlyList<GeoPoint>> RiverApproaches => Definitions
        .Where(definition => definition.RiverCorridorOrder > 0)
        .OrderBy(definition => definition.RiverCorridorOrder)
        .Select(definition => definition.Guide!);

    private static readonly IReadOnlyDictionary<string, GeoPoint> IdentifiedTerminals = Definitions
        .Where(definition => definition.Identifier is not null)
        .ToDictionary(definition => definition.Identifier!, definition => definition.Aliases[0], StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<GeoPoint> ApproachWaypoints = Definitions
        .SelectMany(definition => definition.Guide ?? [])
        .Concat(Definitions.SelectMany(definition => definition.OuterGuide ?? []))
        .Concat(Definitions.Select(definition => definition.AdditionalWaypoint).OfType<GeoPoint>())
        .ToFrozenSet();

    internal static GeoPoint ResolvePosition(RouteStop stop)
    {
        if (stop.PortIdentifier is null)
        {
            return stop.Position;
        }
        if (stop.Kind != RouteStopKind.Port || !IdentifiedTerminals.TryGetValue(stop.PortIdentifier, out var position))
        {
            throw new ArgumentException("The route stop requires a recognized port terminal identifier.", nameof(stop));
        }
        return position;
    }

    internal static IReadOnlyList<GeoPoint>? HarbourApproach(GeoPoint port) =>
        HarbourApproaches.GetValueOrDefault(port)?.Guide;

    internal static (IReadOnlyList<GeoPoint> Guide, string Source)? VerifiedFairway(GeoPoint port) =>
        HarbourApproaches.GetValueOrDefault(port) is { Guide: { } guide, VerifiedFairwaySource: { } source }
            ? (guide, source)
            : null;

    // A harbour can have a common inner guide and a directional outer fairway.
    // On a coastal recovery with no graph vertices, use the other mapped fairway
    // as the heading reference. An unverified directory pin cannot select a branch.
    internal static IReadOnlyList<GeoPoint>? GuideForNetwork(GeoPoint port, GeoPoint other, IReadOnlyList<GeoPoint> network)
    {
        var approach = HarbourApproaches.GetValueOrDefault(port);
        // A common waterway may continue past this terminal's junction with the graph.
        // Keep the whole channel for shared legs, and leave it at the gateway for other destinations.
        if (approach is { Waterway: not null, Gateway: { } junction, Guide: { } fairway } &&
            fairway[^1] != junction && fairway.Contains(junction))
        {
            return fairway.TakeWhile(point => point != junction).Append(junction).ToArray();
        }
        // A canal can also reach the sea in the opposite direction from the shared river.
        // Keep the terminal branch, then follow the mapped channel back to the gateway.
        if (approach is { Waterway: { } channel, Gateway: { } exit, Guide: { } track, WaterwayStart: > 0 })
        {
            var upstream = channel.Guide.Take(approach.WaterwayStart).Reverse().ToArray();
            var exitIndex = Array.IndexOf(upstream, exit);
            if (exitIndex >= 0)
            {
                var anchor = channel.Guide[approach.WaterwayStart];
                return track.TakeWhile(point => point != anchor).Append(anchor)
                    .Concat(upstream.Take(exitIndex + 1)).ToArray();
            }
        }
        if (approach is not { Guide: { } guide, OuterGuide: { } outer })
        {
            return approach?.Guide;
        }
        var usesGateway = network.Contains(outer[^1]) ||
            (network.Count == 0 && HarbourApproach(other) is { } destination &&
             GeographicDistance.Kilometers(outer[^1], destination[^1]) < GeographicDistance.Kilometers(guide[^1], destination[^1]));
        return usesGateway ? guide.Concat(outer).ToArray() : guide;
    }

    // A directory alias can have a different water anchor. Only join a guide at the selected position.
    internal static IReadOnlyList<GeoPoint>? ExactApproach(GeoPoint point) =>
        HarbourApproach(point) is { Count: > 0 } guide && guide[0] == point ? guide : null;

    // Include the outer turns only for a fix nearer the end of the approach.
    // The coastal finder still validates every leg and the final GPS connection.
    internal static IReadOnlyList<GeoPoint>? ApproachToCoordinate(GeoPoint terminal, GeoPoint gps)
    {
        var entry = HarbourApproaches.GetValueOrDefault(terminal);
        if (entry is { Guide: { Count: > 0 } path, OuterGuide: { Count: > 0 } outer } &&
            GeographicDistance.Kilometers(outer[^1], gps) < GeographicDistance.Kilometers(path[^1], gps))
        {
            return path.Concat(outer).ToArray();
        }
        return entry?.Guide;
    }

    internal static GeoPoint NetworkApproach(GeoPoint port)
    {
        var approach = HarbourApproaches.GetValueOrDefault(port);
        return approach?.Gateway ?? approach?.OuterGuide?[^1] ?? approach?.Guide?[^1] ?? port;
    }

    internal static IReadOnlyList<GeoPoint>? MainChannel(GeoPoint port) =>
        HarbourApproaches.GetValueOrDefault(port) is { Waterway: { } river } approach
            ? river.Guide.Skip(approach.WaterwayStart).Take((approach.WaterwayEnd ?? river.Guide.Count - 1) - approach.WaterwayStart + 1).ToArray()
            : null;

    internal static IReadOnlyList<GeoPoint>? SharedHarbourApproach(GeoPoint start, GeoPoint end)
    {
        if (HarbourApproaches.GetValueOrDefault(start) is not { Waterway: { } waterway } departure ||
            HarbourApproaches.GetValueOrDefault(end) is not { } arrival ||
            !ReferenceEquals(waterway, arrival.Waterway) || ReferenceEquals(departure, arrival))
        {
            return null;
        }
        return SharedHarbourApproach(departure, arrival);
    }

    internal static IReadOnlyList<GeoPoint>? SharedHarbourApproach(PortApproachDefinition departure, PortApproachDefinition arrival)
    {
        var waterway = departure.Waterway!;
        var junction = Math.Max(departure.WaterwayStart, arrival.WaterwayStart);
        // A guide can hand off to the sea network before the last estuary waypoint.
        // Count each downstream tail separately so a terminal branch stays intact.
        var departureTail = (departure.WaterwayEnd ?? waterway.Guide.Count - 1) - junction;
        var arrivalTail = (arrival.WaterwayEnd ?? waterway.Guide.Count - 1) - junction;
        if (departureTail < 0 || arrivalTail < 0)
        {
            return null;
        }
        var departureGuide = departure.Guide!;
        var arrivalGuide = arrival.Guide!;
        // A through fairway can pass another terminal before the common junction.
        // Stop there instead of backtracking from the river junction.
        var arrivalIndex = Array.IndexOf(departureGuide.ToArray(), arrivalGuide[0]);
        if (arrivalIndex > 0 && arrivalIndex < departureGuide.Count - departureTail)
            return departureGuide.Take(arrivalIndex + 1).ToArray();
        var departureIndex = Array.IndexOf(arrivalGuide.ToArray(), departureGuide[0]);
        if (departureIndex > 0 && departureIndex < arrivalGuide.Count - arrivalTail)
            return arrivalGuide.Take(departureIndex + 1).Reverse().ToArray();

        return departureGuide.Take(departureGuide.Count - departureTail)
            .Concat(arrivalGuide.Take(arrivalGuide.Count - arrivalTail - 1).Reverse())
            .ToArray();
    }

    internal static bool IsApproachWaypoint(GeoPoint point) => ApproachWaypoints.Contains(point);

    internal static GeoPoint? AdditionalWaypoint(GeoPoint port) => HarbourApproaches.GetValueOrDefault(port)?.AdditionalWaypoint;
}
