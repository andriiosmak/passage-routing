using Passage.Routing.Contracts;

namespace Passage.Routing.Network;

// Retains a projected network position and the existing edge through which it can join the graph.
internal sealed record NetworkAttachment(GeoPoint Point, GeoPoint Start, GeoPoint End);
