using Passage.Routing.Contracts;

namespace Passage.Routing.Algorithms;

// A resolved geographic position and its endpoint policy.
internal sealed record ResolvedRouteStop(GeoPoint Position, bool IsCoordinate);
