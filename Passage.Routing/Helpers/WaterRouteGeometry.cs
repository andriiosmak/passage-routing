using Passage.Routing.Contracts;

namespace Passage.Routing;

// Keeps directory markers out of public polylines without creating new, unchecked edges.
public static class WaterRouteGeometry
{
    public static IReadOnlyList<GeoPoint> Points(IReadOnlyList<GeoPoint> points)
    {
        var start = 0;
        var end = points.Count;
        while (start < end && points[start].IsPortReference)
        {
            start++;
        }
        while (end > start && points[end - 1].IsPortReference)
        {
            end--;
        }
        var water = points.Skip(start).Take(end - start).ToArray();
        if (water.Any(point => point.IsPortReference))
        {
            throw new InvalidOperationException("An internal directory reference cannot be removed without validating the resulting edge.");
        }
        return Array.AsReadOnly(water);
    }
}
