using Passage.Routing.Contracts;

namespace Passage.Routing.Network;

// Retains original feature order and geometry for nearest-line snapping.
internal sealed record NetworkLine(IReadOnlyList<GeoPoint> Points, string? Passage);
