using Passage.Routing.Contracts;

namespace Passage.Routing;

// Supported geographic checks for hosts that need to validate route placement independently.
public interface IMaritimeGeography
{
    /// <summary>Checks exact placement and marks near-shore water inside the review margin as uncertain.</summary>
    GeographicPlacement Classify(GeoPoint point);
    /// <summary>Checks the supplied position against strict land without moving it or applying a harbour guide.</summary>
    GeographicPlacement ClassifyExact(GeoPoint point);
    /// <summary>Checks the complete straight segment with strict geography and propagates caller cancellation.</summary>
    bool CanTravel(GeoPoint start, GeoPoint end, CancellationToken cancellationToken = default);
}
