using Passage.Routing.Geography;
using Passage.Routing.Approaches;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Geometries.Utilities;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Distance;
using NetTopologySuite.Operation.Union;
using Passage.Routing.Exceptions;
using Passage.Routing.Contracts;
using Passage.Routing.Network;

namespace Passage.Routing.Coastal;

// Indexes immutable land polygons, with explicit network canal corridors retained as navigable water.
internal sealed class Coastline
{
    private static readonly GeometryFactory Factory = new();
    private readonly STRtree<IPreparedGeometry> _land = new();

    private readonly STRtree<IPreparedGeometry> _water = new();
    private readonly STRtree<IPreparedGeometry> _structures = new();
    private readonly (Envelope Bounds, IPreparedGeometry Land)[]? _shortcutValidationRegions;
    private readonly Envelope[] _adaptiveClearanceRegions;

    internal Coastline(
        IEnumerable<Geometry> polygons,
        IEnumerable<Geometry>? mappedWater = null,
        IEnumerable<Geometry>? structures = null,
        IEnumerable<(Envelope Bounds, Geometry Land)>? shortcutValidationRegions = null,
        IEnumerable<Envelope>? adaptiveClearanceRegions = null
    ) {
        _adaptiveClearanceRegions = adaptiveClearanceRegions?.ToArray() ?? [];
        _shortcutValidationRegions = shortcutValidationRegions?.Select(
            region => (region.Bounds, PreparedGeometryFactory.Prepare(region.Land))
        ).ToArray();
        foreach (var structure in structures ?? [])
        {
            var prepared = PreparedGeometryFactory.Prepare(structure);
            _structures.Insert(structure.EnvelopeInternal, prepared);
            _land.Insert(structure.EnvelopeInternal, prepared);
        }
        foreach (var polygon in polygons)
        {
            foreach (var part in RoutingData.PolygonParts(polygon))
            {
                if (!part.IsEmpty)
                {
                    _land.Insert(part.EnvelopeInternal, PreparedGeometryFactory.Prepare(part));
                }
            }
        }
        foreach (var polygon in mappedWater ?? [])
        {
            foreach (var part in RoutingData.PolygonParts(polygon))
            {
                _water.Insert(part.EnvelopeInternal, PreparedGeometryFactory.Prepare(part));
            }
        }
        _land.Build();
        _water.Build();
        _structures.Build();
    }

    internal static Coastline LoadDefault(IReadOnlyList<NetworkLine> lines)
    {
        var canals = CoastalData.ReadCanalCorridors(lines).ToArray();
        var polygons = new List<Geometry>();
        foreach (var part in CoastalData.ReadBaseLand())
        {
            var polygon = part.IsValid ? part : part.Buffer(0);
            foreach (var canal in canals)
            {
                if (polygon.EnvelopeInternal.Intersects(canal.EnvelopeInternal))
                {
                    polygon = polygon.Difference(canal);
                }
            }
            polygons.Add(polygon);
        }
        polygons.AddRange(CoastalData.ReadRegionalLand().SelectMany(RoutingData.PolygonParts));
        polygons.AddRange(CoastalData.ReadPortLand());
        return new Coastline(
            polygons,
            CoastalData.ReadMappedWater(),
            CoastalData.ReadHarbourStructures(),
            CoastalData.ReadShortcutValidationRegions(),
            CoastalData.ReadAdaptiveClearanceRegions()
        );
    }

    internal bool IsWater(GeoPoint point)
    {
        var location = Factory.CreatePoint(Coordinate(point));
        return !_structures.Query(location.EnvelopeInternal).Any(polygon => polygon.Covers(location)) &&
            (CoveredByMappedWater(location) || !_land.Query(location.EnvelopeInternal).Any(polygon => polygon.Covers(location)));
    }

    internal GeoPoint ResolvePort(GeoPoint point, bool shorelineOnly = false) =>
        ResolvePort(point, shorelineOnly, out _);

    internal GeoPoint ResolvePort(GeoPoint point, bool shorelineOnly, out bool neededMerge)
    {
        neededMerge = false;
        if (IsWater(point))
        {
            return point;
        }
        if (shorelineOnly)
        {
            return ResolveLandPort(point, out neededMerge);
        }
        var location = Factory.CreatePoint(Coordinate(point));
        Coordinate? mapped = null;
        foreach (var radius in new[] { 0.01, 0.05, 0.25, 1, 5 })
        {
            var area = new Envelope(location.EnvelopeInternal);
            area.ExpandBy(radius);
            mapped = _water.Query(area)
                .Select(water => WaterAnchor(water.Geometry, location))
                .OfType<Coordinate>()
                .OrderBy(candidate => candidate.Distance(location.Coordinate))
                .FirstOrDefault();
            if (mapped is not null && mapped.Distance(location.Coordinate) <= radius)
            {
                break;
            }
        }
        var waterPoint = mapped is null ? null : new GeoPoint(mapped.Y, mapped.X);
        try
        {
            var shoreline = ResolveLandPort(point, out neededMerge);
            return waterPoint is not null && Coordinate(waterPoint).Distance(location.Coordinate) < Coordinate(shoreline).Distance(location.Coordinate)
                ? waterPoint : shoreline;
        }
        catch (MaritimeRouteUnavailableException) when (waterPoint is not null)
        {
            return waterPoint;
        }
    }

    internal Coordinate? WaterAnchor(Geometry water, Point location)
    {
        var nearest = DistanceOp.NearestPoints(water, location)[0];
        if (IsWater(new(nearest.Y, nearest.X)))
        {
            return nearest;
        }
        // Nearest-point rounding can place a boundary coordinate just outside the polygon.
        // Move into mapped water, never extend a route across land to compensate.
        var interior = water.Buffer(-0.000001);
        if (interior.IsEmpty)
        {
            return null;
        }
        nearest = DistanceOp.NearestPoints(interior, location)[0];
        return IsWater(new(nearest.Y, nearest.X)) ? nearest : null;
    }

    private GeoPoint ResolveLandPort(GeoPoint point, out bool neededMerge)
    {
        neededMerge = false;
        if (IsWater(point))
        {
            return point;
        }
        var location = Factory.CreatePoint(Coordinate(point));
        foreach (var polygon in _land.Query(location.EnvelopeInternal))
        {
            if (!polygon.Covers(location))
            {
                continue;
            }
            var shore = DistanceOp.NearestPoints(((Polygon)polygon.Geometry).ExteriorRing, location)[0];
            var dx = shore.X - location.X;
            var dy = shore.Y - location.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length == 0)
            {
                continue;
            }
            foreach (var extension in new[] { 0.0001, 0.00025, 0.0005, 0.001, 0.0025, 0.005 })
            {
                var candidate = new GeoPoint(shore.Y + dy / length * extension, shore.X + dx / length * extension);
                if (IsWater(candidate))
                {
                    return candidate;
                }
            }
        }
        // Merge across tile seams. If the nearest shore and every extension fit
        // inside the window, omitted polygons cannot intersect those probes.
        neededMerge = true;
        var mergedShore = FindMergedShore(location, 0.1) ?? FindMergedShore(location, 5);
        if (mergedShore is { } merged)
        {
            var dx = merged.X - location.X;
            var dy = merged.Y - location.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            for (var direction = 0; direction < 16; direction++)
            {
                var angle = direction * Math.PI / 8;
                var x = length == 0 ? Math.Cos(angle) : dx / length;
                var y = length == 0 ? Math.Sin(angle) : dy / length;
                foreach (var extension in new[] { 0.0001, 0.0005, 0.001, 0.005 })
                {
                    var candidate = new GeoPoint(merged.Y + y * extension, merged.X + x * extension);
                    if (IsWater(candidate))
                    {
                        return candidate;
                    }
                }
                if (length != 0)
                {
                    break;
                }
            }
        }
        throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.EndpointOnLand);
    }

    private Coordinate? FindMergedShore(Point location, double radius)
    {
        var area = new Envelope(location.EnvelopeInternal);
        area.ExpandBy(radius);
        var combined = UnaryUnionOp.Union(_land.Query(area).Select(polygon => polygon.Geometry).ToArray());
        if (combined.IsEmpty) return null;
        var boundary = Factory.CreateMultiLineString(RoutingData.PolygonParts(combined).Cast<Polygon>()
            .Select(polygon => polygon.ExteriorRing).ToArray());
        var shore = DistanceOp.NearestPoints(boundary, location)[0];
        return radius == 5 || shore.Distance(location.Coordinate) + 0.005 < radius ? shore : null;
    }

    internal bool CanTravel(GeoPoint start, GeoPoint end)
    {
        return RouteInputValidation.IsGeographicPosition(start) && RouteInputValidation.IsGeographicPosition(end) &&
            Antimeridian.CheckSegment(start, end, Clear);
    }

    // Optional offshore optimization requires complete detailed reference coverage. A supplied
    // synthetic coastline is complete by construction; production declares its verified windows.
    internal bool HasShortcutCoverage(GeoPoint start, GeoPoint end)
    {
        var bounds = new Envelope(Coordinate(start), Coordinate(end));
        return _shortcutValidationRegions is null || _shortcutValidationRegions.Any(region => region.Bounds.Covers(bounds));
    }

    internal bool HasAdaptiveClearanceCoverage(GeoPoint start, GeoPoint end) =>
        _adaptiveClearanceRegions.Any(region => region.Covers(new Envelope(Coordinate(start), Coordinate(end))));

    internal bool CanUseExtendedShortcut(GeoPoint start, GeoPoint end)
    {
        if (!HasShortcutCoverage(start, end) || !CanTravel(start, end))
        {
            return false;
        }
        var line = Factory.CreateLineString([Coordinate(start), Coordinate(end)]);
        return _shortcutValidationRegions is null || _shortcutValidationRegions.Any(
            region => region.Bounds.Covers(line.EnvelopeInternal) && !region.Land.Intersects(line)
        );
    }

    // Preserve mapped harbour structures and detailed regional restrictions when the
    // worldwide reference supplies the open-water check instead of the coarse base mask.
    internal bool PreservesMappedRestrictions(GeoPoint start, GeoPoint end) =>
        Antimeridian.CheckSegment(
            start,
            end,
            (a, b) =>
            {
                var line = Factory.CreateLineString([a, b]);
                return !_structures.Query(line.EnvelopeInternal).Any(polygon => polygon.Intersects(line)) &&
                    (_shortcutValidationRegions is null || !_shortcutValidationRegions.Any(
                        region => region.Bounds.Intersects(line.EnvelopeInternal) && region.Land.Intersects(line)
                    ));
            }
        );

    // A source-verified fairway may override disagreement in the land masks, but it
    // must not cross an explicit mapped harbour structure.
    internal bool PreservesMappedStructures(GeoPoint start, GeoPoint end) =>
        Antimeridian.CheckSegment(
            start,
            end,
            (a, b) =>
            {
                var line = Factory.CreateLineString([a, b]);
                return !_structures.Query(line.EnvelopeInternal).Any(polygon => polygon.Intersects(line));
            }
        );

    // Measure the whole candidate segment against the detailed independent reference, including its clearance buffer.
    internal bool HasReferenceClearance(GeoPoint start, GeoPoint end, double kilometers)
    {
        if (_shortcutValidationRegions is null)
        {
            return true;
        }
        var a = Coordinate(start);
        var b = Coordinate(end);
        var radius = kilometers / 110 * 1.005;
        var scale = Math.Cos((Math.Max(Math.Abs(a.Y), Math.Abs(b.Y)) + radius) * Math.PI / 180);
        if (scale <= 0 || Math.Abs(a.X - b.X) > 180)
        {
            return false;
        }
        var scaled = Factory.CreateLineString([new(a.X * scale, a.Y), new(b.X * scale, b.Y)]);
        var buffer = AffineTransformation.ScaleInstance(1 / scale, 1).Transform(scaled.Buffer(radius, 12));
        return _shortcutValidationRegions.Any(region => region.Bounds.Covers(buffer.EnvelopeInternal) && !region.Land.Intersects(buffer));
    }

    private bool Clear(Coordinate start, Coordinate end)
    {
        var line = Factory.CreateLineString([start, end]);
        if (_structures.Query(line.EnvelopeInternal).Any(polygon => polygon.Intersects(line)))
        {
            return false;
        }
        var land = _land.Query(line.EnvelopeInternal);
        if (!land.Any(polygon => polygon.Intersects(line)))
        {
            return true;
        }
        // Clip the short segment against local water tiles, never a continental land polygon.
        var remaining = SubtractMappedWater(line);
        return remaining is null || !land.Any(polygon => polygon.Intersects(remaining));
    }

    private bool CoveredByMappedWater(Geometry geometry)
    {
        var remaining = SubtractMappedWater(geometry);
        return remaining is null || remaining.IsEmpty;
    }

    // A null remainder means that a mapped tile entirely covers the remaining geometry.
    private Geometry? SubtractMappedWater(Geometry geometry)
    {
        var remaining = geometry;
        foreach (var water in _water.Query(geometry.EnvelopeInternal))
        {
            if (water.Covers(remaining))
            {
                return null;
            }
            if (water.Intersects(remaining))
            {
                remaining = remaining.Difference(water.Geometry);
            }
        }
        return remaining;
    }

    private static Coordinate Coordinate(GeoPoint point)
    {
        if (point.Longitude is >= -180 and <= 180)
        {
            return new Coordinate(point.Longitude, point.Latitude);
        }
        return new Coordinate(Antimeridian.Normalize(point.Longitude), point.Latitude);
    }

}
