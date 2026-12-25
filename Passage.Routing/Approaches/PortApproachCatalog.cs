using System.Collections.Frozen;
using Passage.Routing.Contracts;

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

    internal static GeoPoint NetworkApproach(GeoPoint port) =>
        HarbourApproaches.GetValueOrDefault(port)?.Gateway ?? HarbourApproach(port)?[^1] ?? port;

    internal static IReadOnlyList<GeoPoint>? MainChannel(GeoPoint port) =>
        HarbourApproaches.GetValueOrDefault(port) is { Waterway: { } river } approach
            ? river.Guide.Skip(approach.WaterwayStart).ToArray()
            : null;

    internal static IReadOnlyList<GeoPoint>? SharedHarbourApproach(GeoPoint start, GeoPoint end)
    {
        if (HarbourApproaches.GetValueOrDefault(start) is not { Waterway: { } waterway } departure ||
            HarbourApproaches.GetValueOrDefault(end) is not { } arrival ||
            !ReferenceEquals(waterway, arrival.Waterway) || ReferenceEquals(departure, arrival))
        {
            return null;
        }
        var junction = Math.Max(departure.WaterwayStart, arrival.WaterwayStart);
        var downstreamCount = waterway.Guide.Count - junction;
        var departureGuide = departure.Guide!;
        var arrivalGuide = arrival.Guide!;
        // A terminal can connect to a mainstem at a branch, and both ports can share
        // the river below that junction. Traverse only the two upstream reaches.
        return departureGuide.Take(departureGuide.Count - downstreamCount + 1)
            .Concat(arrivalGuide.Take(arrivalGuide.Count - downstreamCount).Reverse())
            .ToArray();
    }

    internal static bool IsApproachWaypoint(GeoPoint point) => ApproachWaypoints.Contains(point);

    internal static GeoPoint? AdditionalWaypoint(GeoPoint port) => HarbourApproaches.GetValueOrDefault(port)?.AdditionalWaypoint;
}
