using Passage.Routing.Contracts;

namespace Passage.Routing.Network;

// Stores directed edge weight and source-inclusive, destination-exclusive geometry.
internal sealed record NetworkEdge(double Weight, IReadOnlyList<GeoPoint> Points);
