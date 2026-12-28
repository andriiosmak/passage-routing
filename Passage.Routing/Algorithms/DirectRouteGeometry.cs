using Passage.Routing.Contracts;
using Passage.Routing.Geography;

namespace Passage.Routing.Algorithms;

internal static class DirectRouteGeometry
{
    // Keep long direct routes on the checked longitude/latitude line, with short spherical distance segments.
    internal static GeoPoint[] SubdivideDirectRoute(IReadOnlyList<GeoPoint> inputs)
    {
        const double maximumSegmentDegrees = 5;
        var unwrapped = Antimeridian.Unwrap(inputs);
        var start = unwrapped[0];
        var end = unwrapped[^1];
        var latitudeDelta = end.Latitude - start.Latitude;
        var longitudeDelta = end.Longitude - start.Longitude;
        var count = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(latitudeDelta), Math.Abs(longitudeDelta)) / maximumSegmentDegrees));
        var points = new GeoPoint[count + 1];
        points[0] = start;
        points[^1] = end;
        for (var index = 1; index < count; index++)
        {
            var ratio = (double)index / count;
            points[index] = new GeoPoint(start.Latitude + latitudeDelta * ratio, start.Longitude + longitudeDelta * ratio);
        }
        return points;
    }
}
