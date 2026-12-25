using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;

namespace Passage.Routing;

// Shared request validation for route calculations and compatibility callers.
internal static class RouteInputValidation
{
    // Geographic geometry may legitimately contain unwrapped longitudes.
    internal static bool IsGeographicPosition(GeoPoint? point) =>
        point is not null && double.IsFinite(point.Latitude) && double.IsFinite(point.Longitude) &&
        point.Latitude is >= -90 and <= 90;

    internal static bool IsValidPosition(GeoPoint? point) =>
        point is { IsPortReference: false } && IsGeographicPosition(point) &&
        point.Longitude is >= -180 and <= 180;

    internal static void RequireStops<T>(IReadOnlyList<T> stops)
    {
        ArgumentNullException.ThrowIfNull(stops);
        if (stops.Count < 2)
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.InsufficientStops);
        }
    }

    internal static void ValidateLegacyStops(IReadOnlyList<GeoPoint> stops)
    {
        RequireStops(stops);
        foreach (var point in stops)
        {
            if (!IsValidPosition(point))
            {
                throw new ArgumentException("Route stops must contain finite geographic coordinates.", nameof(stops));
            }
        }
    }
}
