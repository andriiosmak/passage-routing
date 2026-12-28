using NetTopologySuite.Geometries;
using Passage.Routing.Contracts;

namespace Passage.Routing.Geography;

// Keeps a flat route continuous across the dateline and resolves half-world ties consistently.
internal static class Antimeridian
{
    internal static double Normalize(double longitude) =>
        longitude is >= -180 and < 180 ? longitude : ((longitude + 180) % 360 + 360) % 360 - 180;

    internal static double ShortestDelta(double start, double end)
    {
        var delta = Normalize(end) - Normalize(start);
        return delta > 180 ? delta - 360 : delta < -180 ? delta + 360 : delta;
    }

    internal static GeoPoint Interpolate(GeoPoint start, GeoPoint end, double fraction, bool normalizeLongitude)
    {
        var longitude = start.Longitude + ShortestDelta(start.Longitude, end.Longitude) * fraction;
        return new(start.Latitude + (end.Latitude - start.Latitude) * fraction,
            normalizeLongitude ? Normalize(longitude) : longitude);
    }

    internal static bool CheckSegment(GeoPoint start, GeoPoint end, Func<Coordinate, Coordinate, bool> check)
    {
        var a = new Coordinate(Normalize(start.Longitude), start.Latitude);
        var b = new Coordinate(Normalize(end.Longitude), end.Latitude);
        // Exactly 180 degrees follows the segment between the normalized endpoints in either direction.
        if (Math.Abs(a.X - b.X) <= 180)
        {
            return check(a, b);
        }

        var shifted = b.X + (a.X > 0 ? 360 : -360);
        var boundary = a.X > 0 ? 180 : -180;
        var latitude = a.Y + (b.Y - a.Y) * (boundary - a.X) / (shifted - a.X);
        return check(a, new Coordinate(boundary, latitude)) &&
            check(new Coordinate(-boundary, latitude), b);
    }

    internal static GeoPoint[] Unwrap(IReadOnlyList<GeoPoint> points)
    {
        if (points.Count == 0)
        {
            return [];
        }
        var result = new GeoPoint[points.Count];
        result[0] = points[0];
        double offset = 0;
        for (var i = 1; i < points.Count; i++)
        {
            var longitude = points[i].Longitude + offset;
            while (longitude - result[i - 1].Longitude > 180)
            {
                offset -= 360;
                longitude -= 360;
            }
            while (longitude - result[i - 1].Longitude < -180)
            {
                offset += 360;
                longitude += 360;
            }
            var delta = longitude - result[i - 1].Longitude;
            if (Math.Abs(delta) == 180)
            {
                var adjustment = ShortestDelta(points[i - 1].Longitude, points[i].Longitude) - delta;
                offset += adjustment;
                longitude += adjustment;
            }
            result[i] = points[i] with { Longitude = longitude };
        }
        return result;
    }
}
