namespace Passage.Routing.Contracts;

// Determines whether the requested position must be preserved or may use a port anchor.
public enum RouteStopKind
{
    Coordinate,
    Port
}
