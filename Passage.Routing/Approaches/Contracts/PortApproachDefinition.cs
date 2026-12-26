using Passage.Routing.Contracts;

namespace Passage.Routing.Approaches;

// Curated terminal guide and its directory aliases, optional gateway and water-mask metadata.
internal sealed record PortApproachDefinition(
    IReadOnlyList<GeoPoint> Aliases,
    IReadOnlyList<GeoPoint>? Guide,
    string? Identifier = null,
    GeoPoint? Gateway = null,
    int RiverCorridorOrder = 0,
    GeoPoint? AdditionalWaypoint = null,
    ApproachWaterway? Waterway = null,
    int WaterwayStart = 0,
    string? VerifiedFairwaySource = null,
    int? WaterwayEnd = null,
    IReadOnlyList<GeoPoint>? OuterGuide = null
);
