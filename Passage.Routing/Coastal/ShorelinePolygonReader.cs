using NetTopologySuite.Geometries;
using System.Buffers.Binary;

namespace Passage.Routing.Coastal;

// Converts one bounded shoreline shape record into its shells and interior rings.
internal static class ShorelinePolygonReader
{
    internal static Geometry ReadPolygon(byte[] record)
    {
        var span = record.AsSpan();
        if (span.Length < 44) throw new InvalidDataException("Truncated polygon header.");
        var shapeType = BinaryPrimitives.ReadInt32LittleEndian(span);
        if (shapeType is not (5 or 15 or 25)) throw new InvalidDataException("Unsupported indexed land shape.");
        var parts = BinaryPrimitives.ReadInt32LittleEndian(span[36..]);
        var points = BinaryPrimitives.ReadInt32LittleEndian(span[40..]);
        var offsetsAt = 44;
        if (parts <= 0 || points < 4L * parts || offsetsAt + parts * 4L + points * 16L > span.Length)
            throw new InvalidDataException("Malformed indexed land polygon.");
        var pointsAt = offsetsAt + parts * 4;
        var rings = new List<LinearRing>(parts);
        var factory = new GeometryFactory();
        for (var part = 0; part < parts; part++)
        {
            var first = BinaryPrimitives.ReadInt32LittleEndian(span[(offsetsAt + part * 4)..]);
            var last = part + 1 < parts ? BinaryPrimitives.ReadInt32LittleEndian(span[(offsetsAt + (part + 1) * 4)..]) : points;
            if (first < 0 || (part == 0 && first != 0) || last > points || last - (long)first < 4)
                throw new InvalidDataException("Invalid shoreline ring offsets.");
            var coordinates = new Coordinate[last - first];
            for (var i = first; i < last; i++)
            {
                var offset = pointsAt + i * 16;
                coordinates[i - first] = new(BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(span[offset..])), BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(span[(offset + 8)..])));
            }
            if (!coordinates[0].Equals2D(coordinates[^1]) ||
                coordinates.Any(c => !double.IsFinite(c.X) || !double.IsFinite(c.Y)) ||
                SignedArea(coordinates) == 0)
                throw new InvalidDataException("Invalid shoreline ring geometry.");
            rings.Add(factory.CreateLinearRing(coordinates));
        }
        // Shapefile ring winding is clockwise for shells and counter-clockwise for holes.
        var shells = rings.Where(ring => SignedArea(ring.Coordinates) < 0).ToList();
        var holes = rings.Where(ring => SignedArea(ring.Coordinates) >= 0).ToList();
        if (shells.Count == 0) throw new InvalidDataException("Shoreline polygon has no exterior ring.");
        var polygons = shells.Select(shell => factory.CreatePolygon(shell)).ToArray();
        foreach (var hole in holes)
        {
            if (polygons.Any(polygon => polygon.ExteriorRing.EqualsTopologically(hole))) continue;
            var owner = polygons.Where(polygon => polygon.Covers(hole)).OrderBy(polygon => polygon.Area).FirstOrDefault();
            if (owner is null) throw new InvalidDataException("Orphan shoreline hole.");
            var index = Array.IndexOf(polygons, owner);
            polygons[index] = factory.CreatePolygon((LinearRing)owner.ExteriorRing, owner.InteriorRings.Cast<LinearRing>().Append(hole).ToArray());
        }
        return polygons.Length == 1 ? polygons[0] : factory.CreateMultiPolygon(polygons);
    }

    // Translate before taking cross products. Subtracting products near 1,000
    // can otherwise erase the area of a small but valid offshore island.
    private static double SignedArea(Coordinate[] coordinates)
    {
        var origin = coordinates[0];
        double area = 0;
        for (var i = 1; i < coordinates.Length - 2; i++)
        {
            var a = coordinates[i];
            var b = coordinates[i + 1];
            area += (a.X - origin.X) * (b.Y - origin.Y) - (b.X - origin.X) * (a.Y - origin.Y);
        }
        return area / 2;
    }
}
