namespace Passage.Routing.Exceptions;

// Reports that the maritime network cannot produce a complete route for the supplied stops.
public sealed class MaritimeRouteUnavailableException(MaritimeRouteFailure reason)
    : Exception("The maritime network cannot produce this route.")
{
    public MaritimeRouteFailure Reason { get; } = reason;
}
