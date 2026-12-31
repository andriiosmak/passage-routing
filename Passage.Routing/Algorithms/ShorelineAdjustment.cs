using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;

namespace Passage.Routing.Algorithms;

// Try small water-side bends on indexed port voyages. Keep the original assessment
// unless every replacement passes both the coordinate and the network checks.
internal static class ShorelineAdjustment
{
    internal static RouteCalculation Improve(RouteCalculation route, Coastline coast, StrictGeography geo, CancellationToken token)
    {
        if (route.PublicStatus != RouteValidationStatus.IndexedClear ||
            OpenSeaClearanceConfiguration.Reference?.ForSearch() is not { } index) return route;

        bool Clear(GeoPoint a, GeoPoint b, CancellationToken ct) =>
            geo.CanTravel(a, b, ct) && coast.CanTravel(a, b) &&
            coast.PreservesMappedRestrictions(a, b) && index.IsClear(a, b, 0, ct);

        var points = route.WaterPoints.Select(p => p with { Longitude = Antimeridian.Normalize(p.Longitude) }).ToArray();
        if (points.Length < 2) return route;
        var result = new List<GeoPoint>();
        if (route.Points[0].IsPortReference) result.Add(route.Points[0]);
        for (int i = 0; i < points.Length; i++)
        {
            var point = points[i];
            if (geo.CanTravel(point, point, token)) continue;
            if (point.IsCoordinateEndpoint) return route;
            var before = i > 0 ? points[i - 1] : null;
            var after = i + 1 < points.Length ? points[i + 1] : null;
            var replacement = Nearby(point).FirstOrDefault(p =>
                Clear(p, p, token) && (before is null || Clear(before, p, token)) &&
                (after is null || Clear(p, after, token)));
            if (replacement is null) return route;
            if (i == 0 && !route.Points[0].IsPortReference) result.Add(point with { IsPortReference = true });
            points[i] = replacement;
        }

        result.Add(points[0]);
        for (int i = 1; i < points.Length; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            if (!geo.CanTravel(a, b, token))
            {
                var length = GeographicDistance.Kilometers(a, b);
                var bend = Bends(a, b, length).FirstOrDefault(m => Clear(a, m, token) && Clear(m, b, token));
                if (bend is not null) result.Add(bend);
                else
                {
                    var path = new CoastalPathFinder(Clear).TryFindFineShortcut(a, b, length * 1.6, token);
                    if (path is null) return route;
                    result.AddRange(path.Skip(1).SkipLast(1));
                }
            }
            result.Add(b);
        }
        if (route.Points[^1].IsPortReference) result.Add(route.Points[^1]);
        else if (points[^1] != route.Points[^1] with { Longitude = Antimeridian.Normalize(route.Points[^1].Longitude) })
            result.Add(route.Points[^1] with { IsPortReference = true });

        return route with { Points = Array.AsReadOnly(Antimeridian.Unwrap(result)),
            DistanceNauticalMiles = GeographicDistance.NauticalMiles(WaterRouteGeometry.Points(result)) };
    }

    private static IEnumerable<GeoPoint> Nearby(GeoPoint p)
    {
        foreach (var radius in new[] { .03, .06, .10, .15, .22, .35 })
        for (int i = 0; i < 32; i++)
        {
            var angle = i * Math.PI / 16;
            yield return new GeoPoint(p.Latitude + radius * Math.Cos(angle) / 111,
                Antimeridian.Normalize(p.Longitude + radius * Math.Sin(angle) / (111 * Math.Cos(p.Latitude * Math.PI / 180))));
        }
    }

    private static IEnumerable<GeoPoint> Bends(GeoPoint a, GeoPoint b, double length)
    {
        foreach (var offset in new[] { .03, .06, .1, .2, .35, .5, .8, 1, 1.5, 2, 3, 4, 5, 8 })
        {
            if (offset > length * .55) yield break;
            foreach (var fraction in new[] { .5, .25, .75, .125, .875, .0625, .9375 })
            {
                yield return GlobalLandDetourRefiner.OffshoreOffset(a, b, fraction, -offset);
                yield return GlobalLandDetourRefiner.OffshoreOffset(a, b, fraction, offset);
            }
        }
    }
}
