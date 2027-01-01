using Passage.Routing.Approaches;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;

namespace Passage.Routing.Coastal;

// Removes avoidable coastal backtracking while preserving checked water and required approach guides.
internal static class CoastalApproachShortener
{
    private const double ApproachKilometers = 40;
    private const double MinimumShortcutRatio = 1.45;
    private const double MaximumShortcutKilometers = 12;
    private const double OffshoreAttachmentKilometers = 300;
    private const double MinimumReversalSavingKilometers = 0.5;
    private const int MaximumLookahead = 12;
    private const double MinimumDetourSavingKilometers = 10;
    private const int MaximumDetourPasses = 3;

    internal static IReadOnlyList<GeoPoint> Shorten(
        IReadOnlyList<GeoPoint> points,
        Coastline coastline,
        CancellationToken token,
        IReadOnlySet<GeoPoint>? passageWaypoints = null
    ) {
        return ShortenCore(points, coastline, token, null, passageWaypoints);
    }

    internal static IReadOnlyList<GeoPoint> ShortenStrict(
        IReadOnlyList<GeoPoint> points,
        Coastline coastline,
        IReadOnlySet<GeoPoint> protectedPoints,
        CancellationToken token,
        bool offshoreOnly = false
    ) {
        // Keep the same geometric choice when the user reverses a voyage.
        var first = points[0];
        var last = points[^1];
        if (first.Latitude > last.Latitude || (first.Latitude == last.Latitude && first.Longitude > last.Longitude))
        {
            return ShortenStrict(points.Reverse().ToArray(), coastline, protectedPoints, token, offshoreOnly).Reverse().ToArray();
        }
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            return ShortenCore(points, coastline, budget.Token, StrictGeography.Shared, protectedPoints, offshoreOnly);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return points;
        }
    }

    private static IReadOnlyList<GeoPoint> ShortenCore(
        IReadOnlyList<GeoPoint> points,
        Coastline coastline,
        CancellationToken token,
        StrictGeography? strict,
        IReadOnlySet<GeoPoint>? protectedPoints,
        bool offshoreOnly = false
    ) {
        if (points.Count < 3)
        {
            return points;
        }

        var fromStart = new double[points.Count];
        for (var i = 1; i < points.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var a = points[i - 1];
            var b = points[i];
            fromStart[i] = fromStart[i - 1] +
                (a.IsPortReference || b.IsPortReference ? 0 : GeographicDistance.Kilometers(a, b));
        }

        var waterStart = points.First(point => !point.IsPortReference);
        var waterEnd = points.Last(point => !point.IsPortReference);
        var result = new List<GeoPoint>(points.Count) { points[0] };
        for (var i = 0; i < points.Count - 1;)
        {
            token.ThrowIfCancellationRequested();
            var next = i + 1;
            if (!points[i].IsPortReference)
            {
                var maximum = Math.Min(i + MaximumLookahead, points.Count - 1);
                var nearStart = GeographicDistance.Kilometers(waterStart, points[i]) <= OffshoreAttachmentKilometers;
                var reversal = false;
                for (var j = i + 2; j <= maximum; j++)
                {
                    if (points[j].IsPortReference || Protected(points[j - 1], protectedPoints))
                    {
                        break;
                    }
                    var direct = GeographicDistance.Kilometers(points[i], points[j]);
                    var travelled = fromStart[j] - fromStart[i];
                    var local = (fromStart[i] <= ApproachKilometers || fromStart[^1] - fromStart[i] <= ApproachKilometers) &&
                        travelled <= ApproachKilometers && direct <= MaximumShortcutKilometers && travelled >= direct * MinimumShortcutRatio;
                    // A coarse network vertex can extend far past the harbour attachment. Use geographic
                    // proximity, since cumulative route distance includes the very excursion being removed.
                    reversal |= ReversesCourse(points[j - 2], points[j - 1], points[j]);
                    var nearApproach = nearStart || GeographicDistance.Kilometers(waterEnd, points[j]) <= OffshoreAttachmentKilometers ||
                        PortApproachCatalog.IsApproachWaypoint(points[i]) || PortApproachCatalog.IsApproachWaypoint(points[j]);
                    var offshoreBacktrack = nearApproach && reversal && direct <= OffshoreAttachmentKilometers &&
                        travelled - direct >= MinimumReversalSavingKilometers;
                    if (direct > 0 && ((local && CheckedChord(points[i], points[j], coastline, strict, token, extended: false, offshoreOnly, points[i] == waterStart, points[j] == waterEnd)) ||
                        (offshoreBacktrack && CheckedChord(points[i], points[j], coastline, strict, token, extended: true, offshoreOnly, points[i] == waterStart, points[j] == waterEnd))))
                    {
                        next = j;
                    }
                }
            }
            result.Add(points[next]);
            i = next;
        }
        if (offshoreOnly)
        {
            return result;
        }
        IReadOnlyList<GeoPoint> shortened = result;
        for (var pass = 0; pass < MaximumDetourPasses; pass++)
        {
            var improved = ImproveOffshoreDetours(shortened, waterStart, waterEnd, coastline, token, strict, protectedPoints);
            if (ReferenceEquals(improved, shortened))
            {
                break;
            }
            shortened = improved;
        }
        return shortened;
    }

    internal static IReadOnlyList<GeoPoint> ImproveOffshoreDetours(
        IReadOnlyList<GeoPoint> points,
        GeoPoint waterStart,
        GeoPoint waterEnd,
        Coastline coastline,
        CancellationToken token,
        StrictGeography? strict,
        IReadOnlySet<GeoPoint>? protectedPoints
    ) {
        var pathfinder = strict is null ? new CoastalPathFinder(coastline) : new CoastalPathFinder(strict, fineHarbours: true);
        var minimumSaving = strict is null ? MinimumDetourSavingKilometers : MinimumReversalSavingKilometers;
        var result = new List<GeoPoint>(points.Count) { points[0] };
        var changed = false;
        for (var i = 0; i < points.Count - 1;)
        {
            token.ThrowIfCancellationRequested();
            var last = Math.Min(points.Count - 1, i + (strict is null ? 2 : 5));
            var next = i + 1;
            IReadOnlyList<GeoPoint>? replacement = null;
            for (var j = i + 2; j <= last && !points[i].IsPortReference && !points[j].IsPortReference; j++)
            {
                if (Protected(points[j - 1], protectedPoints))
                {
                    break;
                }
                var a = points[i];
                var c = points[j];
                var direct = GeographicDistance.Kilometers(a, c);
                if (direct > OffshoreAttachmentKilometers) continue;
                var original = points.Skip(i).Take(j - i + 1).ToArray();
                var travelled = GeographicDistance.NauticalMiles(original) * 1.852;
                var reversal = ReversalExcess(original);
                var nearApproach = GeographicDistance.Kilometers(waterStart, a) <= OffshoreAttachmentKilometers ||
                    GeographicDistance.Kilometers(waterEnd, c) <= OffshoreAttachmentKilometers ||
                    PortApproachCatalog.IsApproachWaypoint(a) || PortApproachCatalog.IsApproachWaypoint(c);
                if (nearApproach && travelled - direct >= minimumSaving &&
                    reversal >= minimumSaving && coastline.HasShortcutCoverage(a, c))
                {
                    var shortcut = strict is null ? pathfinder.TryFindOffshoreShortcut(a, c, token) :
                        pathfinder.TryFindFineShortcut(a, c, travelled - minimumSaving, token);
                    if (shortcut is not null && travelled - GeographicDistance.NauticalMiles(shortcut) * 1.852 >= minimumSaving &&
                        shortcut.Zip(shortcut.Skip(1)).All(edge => CheckedChord(edge.First, edge.Second, coastline, strict, token, extended: true)) &&
                        (strict is null || ReversalExcess(shortcut) < reversal))
                    {
                        replacement = shortcut;
                        next = j;
                        break;
                    }
                }
            }
            if (replacement is not null)
            {
                result.AddRange(replacement.Skip(1));
                changed = true;
                i = next;
                continue;
            }
            result.Add(points[++i]);
        }
        return changed ? result : points;
    }

    private static bool Protected(GeoPoint point, IReadOnlySet<GeoPoint>? protectedPoints) =>
        PortApproachCatalog.IsApproachWaypoint(point) || protectedPoints?.Contains(point) == true;

    private static bool CheckedChord(
        GeoPoint a,
        GeoPoint b,
        Coastline coastline,
        StrictGeography? strict,
        CancellationToken token,
        bool extended,
        bool offshoreOnly = false,
        bool startsAtTerminal = false,
        bool endsAtTerminal = false
    ) {
        if (strict is not null)
        {
            return strict.CanTravel(a, b, token) &&
                ((!offshoreOnly && coastline.CanUseExtendedShortcut(a, b)) ||
                    (HasOffshoreChordClearance(a, b, strict, token, startsAtTerminal, endsAtTerminal) && coastline.CanTravel(a, b)));
        }
        return extended ? coastline.CanUseExtendedShortcut(a, b) : coastline.CanTravel(a, b);
    }

    internal static bool HasOffshoreChordClearance(
        GeoPoint start,
        GeoPoint end,
        StrictGeography geography,
        CancellationToken token,
        bool startsAtTerminal,
        bool endsAtTerminal
    ) {
        if (geography.HasOffshoreClearance(start, end, token))
        {
            return true;
        }
        // An exact stop can lie just inside the preferred clearance boundary. Permit a short
        // terminal transition only when the rest of the chord has the full offshore clearance.
        const double transitionKilometers = 2;
        var distance = GeographicDistance.Kilometers(start, end);
        if ((!startsAtTerminal && !endsAtTerminal) || distance <= transitionKilometers * 2 ||
            !geography.HasClearance(start, end, 5 * 1.852, token))
        {
            return false;
        }
        var longitudeDelta = end.Longitude - start.Longitude;
        if (Math.Abs(longitudeDelta) > 180)
        {
            return false;
        }
        GeoPoint Interpolate(double fraction) => new(
            start.Latitude + (end.Latitude - start.Latitude) * fraction,
            start.Longitude + longitudeDelta * fraction
        );
        var fraction = transitionKilometers / distance;
        return geography.HasOffshoreClearance(
            startsAtTerminal ? Interpolate(fraction) : start,
            endsAtTerminal ? Interpolate(1 - fraction) : end,
            token
        );
    }

    private static double ReversalExcess(IReadOnlyList<GeoPoint> points)
    {
        var excess = 0.0;
        for (var i = 1; i < points.Count - 1; i++)
        {
            if (ReversesCourse(points[i - 1], points[i], points[i + 1]))
            {
                excess += GeographicDistance.Kilometers(points[i - 1], points[i]) + GeographicDistance.Kilometers(points[i], points[i + 1]) -
                    GeographicDistance.Kilometers(points[i - 1], points[i + 1]);
            }
        }
        return excess;
    }

    private static bool ReversesCourse(GeoPoint before, GeoPoint turn, GeoPoint after)
    {
        var incoming = GeographicDistance.Kilometers(before, turn);
        var outgoing = GeographicDistance.Kilometers(turn, after);
        var chord = GeographicDistance.Kilometers(before, after);
        // A negative dot product between travel legs means the route turns back more than 90 degrees.
        return chord * chord < incoming * incoming + outgoing * outgoing;
    }
}
