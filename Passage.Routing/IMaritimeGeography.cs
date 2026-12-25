using Passage.Routing.Contracts;

namespace Passage.Routing;

// Supported geographic checks for hosts that need to validate route placement independently.
public interface IMaritimeGeography
{
    GeographicPlacement Classify(GeoPoint point);
    GeographicPlacement ClassifyExact(GeoPoint point);
    bool CanTravel(GeoPoint start, GeoPoint end, CancellationToken cancellationToken = default);
}
