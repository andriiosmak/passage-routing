using Passage.Routing.Approaches;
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

        // Search from the same end in both directions so equally safe grid
        // alternatives near a breakwater resolve to the same checked geometry.
        var firstPoint = route.Points[0];
        var lastPoint = route.Points[^1];
        if (firstPoint.Latitude > lastPoint.Latitude ||
            (firstPoint.Latitude == lastPoint.Latitude && firstPoint.Longitude > lastPoint.Longitude))
        {
            var reversed = route with { Points = route.Points.Reverse().ToArray() };
            var improved = Improve(reversed, coast, geo, token);
            return ReferenceEquals(improved, reversed) ? route :
                improved with { Points = Array.AsReadOnly(Antimeridian.Unwrap(improved.Points.Reverse().ToArray())) };
        }

        var points = route.WaterPoints.Select(p => p with { Longitude = Antimeridian.Normalize(p.Longitude) }).ToArray();
        if (points.Length < 2) return route;
        var result = new List<GeoPoint>(points.Length);
        if (route.Points[0].IsPortReference) result.Add(route.Points[0]);
        // Resolve consecutive shallow vertices as a run. A candidate must itself
        // meet the clearance floor; check its incoming and outgoing legs separately
        // below, allowing more than one turn around a projecting bank.
        var moved = new bool[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            var point = points[i];
            if (geo.CanTravel(point, point, token)) continue;
            if (point.IsCoordinateEndpoint) return route;
            var before = i > 0 ? points[i - 1] : null;
            var after = i + 1 < points.Length ? points[i + 1] : null;
            var checkAfter = after is not null && geo.CanTravel(after, after, token);
            GeoPoint? replacement = null;
            var best = -1;
            foreach (var nearby in Nearby(point))
            {
                if (!Clear(nearby, nearby, token)) continue;
                var joins = (before is null || Clear(before, nearby, token) ? 1 : 0) +
                    (!checkAfter || Clear(nearby, after!, token) ? 1 : 0);
                if (joins <= best) continue;
                replacement = nearby;
                best = joins;
                if (best == 2) break;
            }
            if (replacement is null) return route;
            if (i == 0 && !route.Points[0].IsPortReference) result.Add(point with { IsPortReference = true });
            points[i] = replacement;
            moved[i] = true;
        }

        // Process a run between clear anchors together. Short bends near a bank
        // often leave no legal path to the very next graph vertex. Rejoin on the
        // far side only when the whole alternative is checked and no longer.
        var finder = new CoastalPathFinder(Clear);
        result.Add(points[0]);
        for (var i = 1; i < points.Length; i++)
        {
            var a = result[^1];
            var b = points[i];
            if (geo.CanTravel(a, b, token) && (!(moved[i - 1] || moved[i]) || Clear(a, b, token)))
            {
                result.Add(b);
                continue;
            }

            // A new bend must respect both banks and the restrictions on the
            // original reach, even when the failed chord itself cleared the index.
            var length = GeographicDistance.Kilometers(a, b);
            var bend = Bends(a, b, length).FirstOrDefault(m => Clear(a, m, token) && Clear(m, b, token));
            if (bend is not null)
            {
                result.Add(bend);
                result.Add(b);
                continue;
            }
            if (i + 1 < points.Length && CanReshape(b))
            {
                var next = points[i + 1];
                if (Clear(a, next, token))
                {
                    result.Add(next);
                    i++;
                    continue;
                }
                var turn = Nearby(b).FirstOrDefault(m => geo.CanTravel(a, m, token) &&
                    geo.CanTravel(m, next, token) && Clear(a, m, token) && Clear(m, next, token));
                if (turn is not null)
                {
                    result.Add(turn);
                    result.Add(next);
                    i++;
                    continue;
                }
            }
            if (result.Count >= 2 && !result[^2].IsPortReference && CanReshape(a))
            {
                var previous = result[^2];
                if (Clear(previous, b, token))
                {
                    result[^1] = b;
                    continue;
                }
                var turn = Nearby(a).FirstOrDefault(m => geo.CanTravel(previous, m, token) &&
                    geo.CanTravel(m, b, token) && Clear(previous, m, token) && Clear(m, b, token));
                if (turn is not null)
                {
                    result[^1] = turn;
                    result.Add(b);
                    continue;
                }
            }
            // When the inside turn of a channel is fixed, insert a checked
            // bend near either endpoint instead of moving the fixed point. This
            // also avoids a clock-dependent fine-grid search beside the quay.
            if (length is > 0.1 and <= 20)
            {
                var join = Nearby(b).Concat(Nearby(a)).FirstOrDefault(point =>
                    GeographicDistance.Kilometers(a, point) + GeographicDistance.Kilometers(point, b) <= length * 1.6 &&
                    Clear(a, point, token) && Clear(point, b, token));
                if (join is not null)
                {
                    result.Add(join);
                    result.Add(b);
                    continue;
                }
            }
            var detour = length <= 2
                ? CheckedHarbourJoin.Find(a, b, Clear, token)
                : finder.TryFindFineShortcut(a, b, length * 1.6, token);
            if (detour is null)
            {
                // A channel bend may require several new points. Walk forward only
                // through replaceable nodes, testing all legs to the rejoin point.
                var budget = length;
                for (int j = i + 1; j < points.Length && j <= i + 6 && CanReshape(points[j - 1]); j++)
                {
                    budget += GeographicDistance.Kilometers(points[j - 1], points[j]);
                    if (budget > 20) break;
                    if (Clear(a, points[j], token))
                    {
                        detour = [a, points[j]];
                    }
                    else if (j == points.Length - 1 || Clear(points[j], points[j + 1], token))
                    {
                        detour = finder.TryFindFineShortcut(a, points[j], budget * 1.6, token);
                    }
                    if (detour is null) continue;
                    i = j;
                    break;
                }
                if (detour is null) return route;
            }
            result.AddRange(detour.Skip(1));
        }
        if (result.SequenceEqual(route.Points)) return route;
        for (var edge = 1; edge < result.Count; edge++)
        {
            if (result[edge - 1].IsPortReference) continue;
            if (!Clear(result[edge - 1], result[edge], token)) return route;
        }
        if (route.Points[^1].IsPortReference) result.Add(route.Points[^1]);
        else if (points[^1] != route.Points[^1] with { Longitude = Antimeridian.Normalize(route.Points[^1].Longitude) })
            result.Add(route.Points[^1] with { IsPortReference = true });

        return route with { Points = Array.AsReadOnly(Antimeridian.Unwrap(result)),
            DistanceNauticalMiles = GeographicDistance.NauticalMiles(WaterRouteGeometry.Points(result)) };
    }

    private static bool CanReshape(GeoPoint point) =>
        !point.IsCoordinateEndpoint && !PortApproachCatalog.IsApproachWaypoint(point);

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
