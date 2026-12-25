using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Network;

namespace Passage.Routing;

// Exposes geographic validation while keeping spatial indexes and data loading internal.
public sealed class MaritimeGeography : IMaritimeGeography
{
    public static string ValidationVersion => StrictGeography.Version;

    public static MaritimeGeography Default { get; } = new();

    private MaritimeGeography()
    {
    }

    public GeographicPlacement Classify(GeoPoint point) => StrictGeography.Shared.Classify(point);

    public GeographicPlacement ClassifyExact(GeoPoint point) => StrictGeography.Shared.ClassifyExact(point);

    public bool CanTravel(GeoPoint start, GeoPoint end, CancellationToken cancellationToken = default) =>
        StrictGeography.Shared.CanTravel(start, end, cancellationToken);

    // Uses the coastal policy for checking port-route geometry, including mapped water and canals.
    public bool CanTravelPortRoute(GeoPoint start, GeoPoint end) =>
        MaritimeNetworkLoader.LoadDefault().Coastline!.CanTravel(start, end);

    // Compatibility validation for callers using the legacy point-based route contract.
    public void ValidateCoordinateEndpoints(IEnumerable<GeoPoint> stops) =>
        StrictGeography.Shared.ValidateCoordinateEndpoints(stops);

    // Validates compatibility route inputs before a host reuses a cached calculation.
    public void ValidateRouteInputs(IReadOnlyList<GeoPoint> stops)
    {
        RouteInputValidation.ValidateLegacyStops(stops);
        ValidateCoordinateEndpoints(stops);
    }

}
