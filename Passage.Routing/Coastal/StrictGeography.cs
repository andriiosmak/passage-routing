using Passage.Routing.Network;
using Passage.Routing.Geography;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Geometries.Utilities;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Operation.Distance;
using System.Runtime.CompilerServices;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;

namespace Passage.Routing.Coastal;

// Checks GSHHG and pinned regional land corrections with a conservative review band, without port anchoring.
internal sealed class StrictGeography
{
    internal const string Version = "gshhg-2.3.7-hf-8ce65e53-adaptive-clearance-river-canal-transit-v35";
    private static readonly Lazy<StrictGeography> Default = new(
        () => new(
            ReadReconciledShoreline()
                .Concat(CoastalData.ReadRegionalLand())
                .Concat(CoastalData.ReadHarbourStructures())
        )
    );
    private static IEnumerable<Geometry> ReadReconciledShoreline()
    {
        var water = RoutingData.ReadGeometry("Passage.Routing.UnitedStatesHarbourChannelsEstuaryWater");
        var prepared = PreparedGeometryFactory.Prepare(water);
        foreach (var part in CoastalData.ReadBaseLand())
        {
            if (!prepared.Intersects(part))
            {
                yield return part;
                continue;
            }
            var corrected = (part.IsValid ? part : part.Buffer(0)).Difference(water);
            foreach (var piece in RoutingData.PolygonParts(corrected)) yield return piece;
        }
    }

    private static readonly GeometryFactory Factory = new();
    private readonly STRtree<IPreparedGeometry> land = new();
    private readonly ConditionalWeakTable<IPreparedGeometry, IndexedFacetDistance> shoreDistances = new();
    internal static StrictGeography Shared => Default.Value;

    private readonly Func<Envelope, IEnumerable<IPreparedGeometry>> queryLand;

    internal StrictGeography(Func<Envelope, IEnumerable<IPreparedGeometry>> queryLand)
    {
        this.queryLand = queryLand;
        land.Build();
    }

    internal StrictGeography(IEnumerable<Geometry> geometries)
    {
        foreach (var geometry in geometries)
        {
            Add(geometry);
        }
        land.Build();
        queryLand = land.Query;
    }

    private void Add(Geometry geometry)
    {
        if (geometry is Polygon)
        {
            land.Insert(geometry.EnvelopeInternal, PreparedGeometryFactory.Prepare(geometry));
            return;
        }
        if (geometry is not GeometryCollection)
        {
            throw new InvalidDataException("Strict geography requires polygon data.");
        }
        for (var i = 0; i < geometry.NumGeometries; i++)
        {
            Add(geometry.GetGeometryN(i));
        }
    }

    internal GeographicPlacement Classify(GeoPoint point)
    {
        var placement = ClassifyExact(point);
        if (placement != GeographicPlacement.Water)
        {
            return placement;
        }
        var location = Factory.CreatePoint(new Coordinate(Antimeridian.Normalize(point.Longitude), point.Latitude));
        return ClearPointWithMargin(location) ? GeographicPlacement.Water : GeographicPlacement.Uncertain;
    }

    internal GeographicPlacement ClassifyExact(GeoPoint point)
    {
        if (!RouteInputValidation.IsGeographicPosition(point) || Math.Abs(point.Latitude) > 80)
        {
            return GeographicPlacement.Uncertain;
        }
        var location = Factory.CreatePoint(new Coordinate(Antimeridian.Normalize(point.Longitude), point.Latitude));
        // Boundary is uncertainty, including conservative artificial source tile seams.
        if (land.Query(location.EnvelopeInternal).Any(p => p.Contains(location)))
        {
            return GeographicPlacement.Land;
        }
        if (land.Query(location.EnvelopeInternal).Any(p => p.Intersects(location)))
        {
            return GeographicPlacement.Uncertain;
        }
        return GeographicPlacement.Water;
    }

    internal void ValidateCoordinateEndpoints(IEnumerable<GeoPoint> points)
    {
        foreach (var point in points)
        {
            if (!point.IsCoordinateEndpoint)
            {
                continue;
            }
            ValidateCoordinateEndpoint(point);
        }
    }

    internal void ValidateCoordinateEndpoint(GeoPoint point, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var placement = ClassifyExact(point);
        if (placement != GeographicPlacement.Water)
        {
            throw new MaritimeRouteUnavailableException(placement == GeographicPlacement.Land ? MaritimeRouteFailure.PointOnLand : MaritimeRouteFailure.ValidationUncertain);
        }
        if (!CanTravel(point, point, token))
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
    }

    internal bool CanTravel(GeoPoint start, GeoPoint end) => CanTravel(start, end, default);

    internal bool CanTravel(GeoPoint start, GeoPoint end, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!RouteInputValidation.IsGeographicPosition(start) || !RouteInputValidation.IsGeographicPosition(end) ||
            Math.Abs(start.Latitude) > 80 || Math.Abs(end.Latitude) > 80)
        {
            return false;
        }
        return Antimeridian.CheckSegment(start, end, (a, b) => Clear(a, b, token));
    }

    internal const double PreferredOffshoreClearanceNauticalMiles = 10;
    internal const double PreferredOffshoreClearanceKilometers = PreferredOffshoreClearanceNauticalMiles * 1.852;

    internal bool HasOffshoreClearance(GeoPoint start, GeoPoint end, CancellationToken token)
        => HasClearance(start, end, PreferredOffshoreClearanceKilometers, token);

    internal bool HasClearance(GeoPoint start, GeoPoint end, double kilometers, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!RouteInputValidation.IsGeographicPosition(start) || !RouteInputValidation.IsGeographicPosition(end) ||
            Math.Abs(start.Latitude) > 80 || Math.Abs(end.Latitude) > 80)
        {
            return false;
        }
        return Antimeridian.CheckSegment(start, end, (a, b) => ClearOffshore(a, b, kilometers, token));
    }

    private bool ClearOffshore(Coordinate start, Coordinate end, double kilometers, CancellationToken token)
    {
        // First use the existing indexed distance as a conservative, cheap screen. Near land,
        // scale longitude locally so that the full segment receives an approximately metric buffer.
        var radius = kilometers / KilometersPerDegree * 1.005;
        var scale = LongitudeScale(Math.Max(Math.Abs(start.Y), Math.Abs(end.Y)) + radius);
        var line = Factory.CreateLineString([start, end]);
        if (ClearOfLand(line, radius / scale, token))
        {
            return true;
        }
        var scaled = Factory.CreateLineString([new(start.X * scale, start.Y), new(end.X * scale, end.Y)]);
        var buffer = AffineTransformation.ScaleInstance(1 / scale, 1).Transform(scaled.Buffer(radius, 12));
        foreach (var (polygon, shift) in NearbyLand(line.EnvelopeInternal, radius / scale))
        {
            token.ThrowIfCancellationRequested();
            if (polygon.Intersects(Shift(buffer, shift)))
            {
                return false;
            }
        }
        return true;
    }

    internal bool IsNarrowPassage(GeoPoint start, GeoPoint end, CancellationToken token)
    {
        var latitude = (start.Latitude + end.Latitude) / 2;
        var longitude = Antimeridian.Normalize(start.Longitude + Antimeridian.ShortestDelta(start.Longitude, end.Longitude) / 2);
        var longitudeKilometers = KilometersPerDegree * LongitudeScale(latitude);
        var east = Antimeridian.ShortestDelta(start.Longitude, end.Longitude) * longitudeKilometers;
        var north = (end.Latitude - start.Latitude) * KilometersPerDegree;
        var span = Math.Sqrt(east * east + north * north);
        if (span == 0 || Math.Abs(latitude) > 80)
        {
            return false;
        }
        var width = PreferredOffshoreClearanceKilometers * 2;
        var dx = -north / span * width / longitudeKilometers;
        var dy = east / span * width / KilometersPerDegree;
        var left = double.PositiveInfinity;
        var right = double.PositiveInfinity;
        foreach (var (polygon, shift) in NearbyLand(new Envelope(longitude, longitude, latitude, latitude), width / longitudeKilometers))
        {
            token.ThrowIfCancellationRequested();
            var origin = new Coordinate(longitude + shift, latitude);
            left = Math.Min(left, CrossSectionBankDistance(polygon, origin, -dx, -dy, width));
            right = Math.Min(right, CrossSectionBankDistance(polygon, origin, dx, dy, width));
            if (left + right <= width)
            {
                return true;
            }
        }
        return false;
    }

    private static double CrossSectionBankDistance(IPreparedGeometry polygon, Coordinate origin, double dx, double dy, double width)
    {
        bool Hits(double fraction) => polygon.Intersects(Factory.CreateLineString([origin, new(origin.X + dx * fraction, origin.Y + dy * fraction)]));
        if (!Hits(1))
        {
            return double.PositiveInfinity;
        }
        var low = 0.0;
        var high = 1.0;
        for (var i = 0; i < 7; i++)
        {
            var middle = (low + high) / 2;
            if (Hits(middle))
            {
                high = middle;
            }
            else
            {
                low = middle;
            }
        }
        // The lower bound conservatively preserves borderline narrow passages.
        return low * width;
    }

    private const double KilometersPerDegree = 110;
    private const double MinimumClearanceKilometers = 0.025;
    private const double MaximumClearanceKilometers = 1;
    // A local cross-section avoids treating islands across a bay as channel walls.
    private const double BankSearchKilometers = 0.35;
    private static readonly double[] LongitudeShifts = [0, -360, 360];

    // New locks at Brunsbüttel and Holtenau. The transit axes are taken
    // from the mapped canal centreline and clipped at the gate structures.
    // Only the central strip of each chamber is narrower than the normal rule.
    private readonly record struct LockChamber(double West, double WestLatitude, double East, double EastLatitude)
    {
        internal bool Contains(Coordinate point)
        {
            var longitude = Antimeridian.Normalize(point.X);
            // Allow for the floating-point round trip through the bank projection at a gate.
            const double longitudeTolerance = 1e-8;
            if (longitude < West - longitudeTolerance || longitude > East + longitudeTolerance) return false;
            var latitude = WestLatitude + (EastLatitude - WestLatitude) * ((longitude - West) / (East - West));
            return Math.Abs(point.Y - latitude) * KilometersPerDegree <= .012;
        }
    }

    private static readonly LockChamber[] Chambers =
    [
        new(9.1424, 53.89204, 9.1490, 53.89548),
        new(10.1371, 54.36682, 10.1456, 54.36566)
    ];

    private const double LockClearanceKilometers = .010;

    private bool HasLockClearance(Coordinate start, Coordinate end, CancellationToken token)
    {
        if (end.X < start.X) return HasLockClearance(end, start, token);
        if (start.Y is < 53.8 or > 54.4 || end.Y is < 53.8 or > 54.4) return false;

        var shift = start.X - Antimeridian.Normalize(start.X);
        foreach (var chamber in Chambers)
        {
            var west = chamber.West + shift;
            var east = chamber.East + shift;
            if (end.X < west || start.X > east) continue;
            Coordinate At(double longitude) => new(longitude,
                start.Y + (end.Y - start.Y) * ((longitude - start.X) / (end.X - start.X)));
            var entry = start.X < west ? At(west) : start;
            var exit = end.X > east ? At(east) : end;
            if (chamber.Contains(entry) && chamber.Contains(exit) &&
                (start.X >= west || HasMetricMargin(start, entry, MinimumClearanceKilometers, token)) &&
                (end.X <= east || HasMetricMargin(exit, end, MinimumClearanceKilometers, token)) &&
                HasMetricMargin(entry, exit, LockClearanceKilometers, token)) return true;
        }
        return false;
    }

    private bool Clear(Coordinate start, Coordinate end, CancellationToken token)
    {
        if (!HasMetricMargin(start, end, MinimumClearanceKilometers, token) && !HasLockClearance(start, end, token))
        {
            return false;
        }
        token.ThrowIfCancellationRequested();

        var east = (end.X - start.X) * LongitudeScale((start.Y + end.Y) / 2);
        var north = end.Y - start.Y;
        var span = Math.Sqrt(east * east + north * north);
        if (span == 0)
        {
            return true;
        }

        // Channel width can jump at a bank vertex. Anchor probes to the shore
        // so that a redundant waypoint cannot move the probes past a short opening.
        var scale = LongitudeScale((start.Y + end.Y) / 2);
        var length = span * KilometersPerDegree;
        var stations = new SortedSet<double> { 0, length };
        var radius = BankSearchKilometers / KilometersPerDegree;
        var searchRadius = radius / LongitudeScale(Math.Max(Math.Abs(start.Y), Math.Abs(end.Y)) + radius);
        foreach (var (area, shift) in NearbyLand(new Envelope(start, end), searchRadius))
        {
            token.ThrowIfCancellationRequested();
            var search = new Envelope(start.X + shift, end.X + shift, start.Y, end.Y);
            search.ExpandBy(searchRadius, radius);
            foreach (var edge in banks.GetValue(area, IndexBanks).Query(search))
            {
                AddStation(edge.P0);
                AddStation(edge.P1);
            }

            void AddStation(Coordinate vertex)
            {
                var x = (vertex.X - (start.X + shift)) * scale;
                var y = vertex.Y - start.Y;
                if (Math.Abs(x * north - y * east) > radius * span) return;
                var distance = (x * east + y * north) / span * KilometersPerDegree;
                if (distance > 0 && distance < length) stations.Add(distance);
            }
        }

        bool Check(double distance)
        {
            token.ThrowIfCancellationRequested();
            var ratio = distance / length;
            var point = new Coordinate(start.X + (end.X - start.X) * ratio, start.Y + north * ratio);
            return ClearAcrossChannel(point, -north / span, east / span, token);
        }

        if (!Check(0)) return false;
        double previous = 0;
        foreach (var station in stations)
        {
            if (station == 0) continue;
            // Probe between bank events as well as at their edges. Keep the
            // existing ten-kilometre maximum spacing on long offshore reaches.
            var intervals = Math.Max(2, (int)Math.Ceiling((station - previous) / 10));
            for (var i = 1; i < intervals; i++)
            {
                if (!Check(previous + (station - previous) * i / intervals)) return false;
            }
            if (!Check(station)) return false;
            previous = station;
        }
        return true;
    }

    private bool ClearPointWithMargin(Point point) =>
        HasMetricMargin(point.Coordinate, point.Coordinate, MaximumClearanceKilometers, default);

    private bool HasMetricMargin(Coordinate start, Coordinate end, double kilometers, CancellationToken token)
    {
        // Use an enclosing square for the index lookup, then measure each nearby
        // bank in a local plane. Use the smallest longitude scale over the search area.
        var radius = kilometers / KilometersPerDegree;
        var scale = LongitudeScale(Math.Max(Math.Abs(start.Y), Math.Abs(end.Y)) + radius);
        var envelope = new Envelope(start, end);
        Coordinate Project(Coordinate p) => new((p.X - start.X) * scale, p.Y - start.Y);
        var leg = new LineSegment(Project(start), Project(end));
        foreach (var (area, shift) in NearbyLand(envelope, radius / scale))
        {
            token.ThrowIfCancellationRequested();
            var origin = new Coordinate(start.X + shift, start.Y);
            if (area.Intersects(Factory.CreatePoint(origin))) return false;

            var search = new Envelope(origin, new Coordinate(end.X + shift, end.Y));
            search.ExpandBy(radius / scale, radius);
            Coordinate Local(Coordinate p) => new((p.X - origin.X) * scale, p.Y - origin.Y);
            foreach (var bank in banks.GetValue(area, IndexBanks).Query(search))
            {
                if (leg.Distance(new LineSegment(Local(bank.P0), Local(bank.P1))) <= radius)
                    return false;
            }
        }
        return true;
    }

    private bool ClearOfLand(Geometry geometry, double radius, CancellationToken token = default)
    {
        foreach (var (polygon, shift) in NearbyLand(geometry.EnvelopeInternal, radius))
        {
            token.ThrowIfCancellationRequested();
            var local = Shift(geometry, shift);
            if (polygon.Intersects(local) ||
                shoreDistances.GetValue(polygon, static item => new IndexedFacetDistance(item.Geometry)).IsWithinDistance(local, radius))
            {
                return false;
            }
        }
        return true;
    }

    // The bank probe only needs boundary hits. Overlaying the whole continental
    // polygon for every 700 m transect is particularly expensive around estuaries.
    private readonly ConditionalWeakTable<IPreparedGeometry, STRtree<LineSegment>> banks = new();

    private static STRtree<LineSegment> IndexBanks(IPreparedGeometry area)
    {
        var index = new STRtree<LineSegment>();
        var boundary = area.Geometry.Boundary;
        for (var ring = 0; ring < boundary.NumGeometries; ring++)
        {
            var vertices = boundary.GetGeometryN(ring).Coordinates;
            for (var i = 1; i < vertices.Length; i++)
            {
                var a = vertices[i - 1];
                var b = vertices[i];
                index.Insert(new Envelope(a, b), new LineSegment(a, b));
            }
        }
        index.Build();
        return index;
    }

    private IEnumerable<Coordinate> BankHits(IPreparedGeometry area, LineString transect)
    {
        var candidates = banks.GetValue(area, IndexBanks).Query(transect.EnvelopeInternal);
        var hits = new List<Coordinate>();
        var cross = new NetTopologySuite.Algorithm.RobustLineIntersector();
        foreach (var edge in candidates)
        {
            cross.ComputeIntersection(transect.GetCoordinateN(0), transect.GetCoordinateN(1), edge.P0, edge.P1);
            for (var i = 0; i < cross.IntersectionNum; i++) hits.Add(cross.GetIntersection(i));
        }
        return hits;
    }

    private bool ClearAcrossChannel(Coordinate point, double east, double north, CancellationToken token)
    {
        var longitudeKilometers = KilometersPerDegree * LongitudeScale(point.Y);
        var left = double.PositiveInfinity;
        var right = double.PositiveInfinity;
        var envelope = new Envelope(point);
        var radius = BankSearchKilometers / longitudeKilometers;
        foreach (var (polygon, shift) in NearbyLand(envelope, radius))
        {
            token.ThrowIfCancellationRequested();
            var center = new Coordinate(point.X + shift, point.Y);
            var dx = east * BankSearchKilometers / longitudeKilometers;
            var dy = north * BankSearchKilometers / KilometersPerDegree;
            var across = Factory.CreateLineString([new(center.X - dx, center.Y - dy), new(center.X + dx, center.Y + dy)]);
            if (!polygon.Intersects(across))
            {
                continue;
            }
            foreach (var hit in BankHits(polygon, across))
            {
                var signed = (hit.X - center.X) * longitudeKilometers * east + (hit.Y - center.Y) * KilometersPerDegree * north;
                if (signed < 0)
                {
                    left = Math.Min(left, -signed);
                }
                else
                {
                    right = Math.Min(right, signed);
                }
            }
        }

        // The full segment already passed the floor. Only a measured channel can require more.
        if (point.Y is >= 53.8 and <= 54.4 && Chambers.Any(chamber => chamber.Contains(point)))
            return HasMetricMargin(point, point, LockClearanceKilometers, token);

        var clearance = (left + right) / 4;
        return !double.IsFinite(clearance) || clearance <= MinimumClearanceKilometers ||
            HasMetricMargin(point, point, clearance, token);
    }

    private IEnumerable<(IPreparedGeometry Polygon, double Shift)> NearbyLand(Envelope original, double radius)
    {
        foreach (var shift in LongitudeShifts)
        {
            var envelope = new Envelope(original.MinX + shift, original.MaxX + shift, original.MinY, original.MaxY);
            envelope.ExpandBy(radius);
            if (envelope.MaxX < -180 || envelope.MinX > 180)
            {
                continue;
            }
            foreach (var polygon in queryLand(envelope))
            {
                yield return (polygon, shift);
            }
        }
    }

    private static Geometry Shift(Geometry geometry, double shift)
    {
        if (shift == 0)
        {
            return geometry;
        }
        var copy = geometry.Copy();
        copy.Apply(new LongitudeShift(shift));
        copy.GeometryChanged();
        return copy;
    }

    private static double LongitudeScale(double latitude) => Math.Cos(latitude * Math.PI / 180);

    // Shifts query geometry to inspect both sides of the dateline without copying the dataset.
    private sealed class LongitudeShift(double shift) : ICoordinateFilter
    {
        public void Filter(Coordinate coordinate) => coordinate.X += shift;
    }
}
