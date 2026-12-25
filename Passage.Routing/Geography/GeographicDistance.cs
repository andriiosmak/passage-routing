using Passage.Routing.Contracts;

namespace Passage.Routing.Geography;

// Ports the spherical distance and segment projection used by Turf 7.3.5.
internal static class GeographicDistance
{
    internal const double EarthRadiusKilometers = 6371.0088;

    internal static double Kilometers(GeoPoint a, GeoPoint b)
    {
        var dLat = Radians(b.Latitude - a.Latitude);
        var dLon = Radians(b.Longitude - a.Longitude);
        var h = Math.Pow(Math.Sin(dLat / 2), 2)
            + Math.Pow(Math.Sin(dLon / 2), 2) * Math.Cos(Radians(a.Latitude)) * Math.Cos(Radians(b.Latitude));
        // Rounding near antipodes can otherwise put h just outside the valid interval.
        h = Math.Clamp(h, 0, 1);
        return 2 * Math.Atan2(Math.Sqrt(h), Math.Sqrt(1 - h)) * EarthRadiusKilometers;
    }

    internal static double SegmentKilometers(GeoPoint point, GeoPoint start, GeoPoint end)
    {
        return Kilometers(point, ClosestPointOnSegment(point, start, end));
    }

    internal static GeoPoint ClosestPointOnSegment(GeoPoint point, GeoPoint start, GeoPoint end)
    {
        if (point == start || point == end)
        {
            return point;
        }
        var a = Vector.From(start);
        var b = Vector.From(end);
        var c = Vector.From(point);
        var axis = Vector.Cross(a, b);
        if (axis.IsZero())
        {
            return Vector.Dot(a, b) > 0 ? end : point;
        }
        var target = Vector.Cross(axis, c);
        if (target.IsZero())
        {
            return end;
        }
        var intersection = Vector.Cross(target, axis).Normalize();
        var opposite = new Vector(-intersection.X, -intersection.Y, -intersection.Z);
        var closest = Vector.Dot(c, intersection) > Vector.Dot(c, opposite) ? intersection : opposite;
        var normal = axis.Normalize();
        if (Vector.Dot(Vector.Cross(a, closest), normal) >= 0 && Vector.Dot(Vector.Cross(closest, b), normal) >= 0)
        {
            return new GeoPoint(Degrees(Math.Asin(Math.Clamp(closest.Z, -1, 1))), Degrees(Math.Atan2(closest.Y, closest.X)));
        }
        return Vector.Dot(a, c) > Vector.Dot(b, c) ? start : end;
    }

    internal static double NauticalMiles(IReadOnlyList<GeoPoint> points)
    {
        double distance = 0;
        for (var index = 1; index < points.Count; index++)
        {
            // Directory reference links may cross a quay/city footprint; they are not part of the maritime distance.
            if (!points[index - 1].IsPortReference && !points[index].IsPortReference)
            {
                distance += Kilometers(points[index - 1], points[index]) / 1.852;
            }
        }
        return distance;
    }

    private static double Radians(double degrees)
    {
        return (degrees % 360) * Math.PI / 180;
    }

    private static double Degrees(double radians)
    {
        return (radians % (2 * Math.PI)) * 180 / Math.PI;
    }

    // Keeps spherical projection arithmetic in double precision without heap allocations.
    private readonly record struct Vector(double X, double Y, double Z)
    {
        internal static Vector From(GeoPoint point)
        {
            var latitude = Radians(point.Latitude);
            var longitude = Radians(point.Longitude);
            return new(
                Math.Cos(latitude) * Math.Cos(longitude),
                Math.Cos(latitude) * Math.Sin(longitude),
                Math.Sin(latitude)
            );
        }

        internal bool IsZero()
        {
            return X == 0 && Y == 0 && Z == 0;
        }

        internal Vector Normalize()
        {
            var magnitude = Math.Sqrt(X * X + Y * Y + Z * Z);
            return new(X / magnitude, Y / magnitude, Z / magnitude);
        }

        internal static double Dot(Vector a, Vector b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

        internal static Vector Cross(Vector a, Vector b)
        {
            return new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }
    }
}
