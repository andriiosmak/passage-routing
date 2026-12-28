using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;

namespace Passage.Routing.Algorithms;

// Preserve both endpoints. An exact coordinate or a saved berth must never be moved by a grid repair.
internal static class CheckedHarbourJoin
{
    internal static IReadOnlyList<GeoPoint>? Find(
        GeoPoint start,
        GeoPoint end,
        Func<GeoPoint, GeoPoint, CancellationToken, bool> clear,
        CancellationToken token
    ) {
        token.ThrowIfCancellationRequested();
        if (GlobalLandDetourRefiner.IsReverse(start, end))
            return Find(end, start, clear, token)?.Reverse().ToArray();

        if (!clear(start, start, token) || !clear(end, end, token)) return null;
        var span = GeographicDistance.Kilometers(start, end);
        if (span == 0) return null;

        // Start with a single turn between the endpoints. The midpoint and quarter
        // points also avoid dozens of long indexed checks per near-shore grid step.
        ReadOnlySpan<double> offsets = [-.025, .025, -.05, .05, -.1, .1, -.2, .2, -.5, .5, -1, 1, -2, 2, -4, 4, -8, 8, -12, 12];
        ReadOnlySpan<double> fractions = [0.5, 0.25, 0.75, 0.1, 0.9];
        foreach (var offset in offsets)
        {
            if (Math.Abs(offset) > span / 2) break;
            foreach (var fraction in fractions)
            {
                var turn = GlobalLandDetourRefiner.OffshoreOffset(start, end, fraction, offset);
                if (clear(start, turn, token) && clear(turn, end, token)) return [start, turn, end];
            }
        }
        // A breakwater can sit at the very end of a long leg. Search in physical
        // units there once a central bend fails. Check the short leg first.
        ReadOnlySpan<double> radii = [0.1, 0.25, 0.5, 1, 2, 4, 8, 12];
        foreach (var radius in radii)
        {
            if (radius > span) break;
            for (var i = 0; i < 16; i++)
            {
                var angle = i * Math.PI / 8;
                var along = radius * Math.Cos(angle) / span;
                var normal = radius * Math.Sin(angle);
                var nearStart = GlobalLandDetourRefiner.OffshoreOffset(start, end, along, normal);
                if (clear(start, nearStart, token) && clear(nearStart, end, token)) return [start, nearStart, end];
                var nearEnd = GlobalLandDetourRefiner.OffshoreOffset(start, end, 1 - along, normal);
                if (clear(nearEnd, end, token) && clear(start, nearEnd, token)) return [start, nearEnd, end];
            }
        }
        return new CoastalPathFinder(clear).TryFindFineShortcut(start, end, span * 2, token);
    }
}
