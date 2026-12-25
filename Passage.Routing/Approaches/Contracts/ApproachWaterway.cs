using Passage.Routing.Contracts;

namespace Passage.Routing.Approaches;

// A shared ordered channel with multiple port anchors along its length.
internal sealed record ApproachWaterway(IReadOnlyList<GeoPoint> Guide);
