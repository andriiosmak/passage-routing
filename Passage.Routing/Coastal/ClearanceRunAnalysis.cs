using Passage.Routing.Contracts;
using Passage.Routing.Geography;

namespace Passage.Routing.Coastal;

internal static class ClearanceRunAnalysis
{
    internal static (int Start, int End)? FindClearanceRun(
        IReadOnlyList<GeoPoint> points,
        Coastline coastline,
        CancellationToken token
    ) {
        var target = StrictGeography.PreferredOffshoreClearanceKilometers;
        var first = 0;
        var distance = 0d;
        for (var i = 1; i < points.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var start = points[i - 1];
            var end = points[i];
            if (start.IsPortReference || end.IsPortReference || !coastline.HasShortcutCoverage(start, end) ||
                !coastline.HasReferenceClearance(start, end, target))
            {
                distance = 0;
                first = i;
                continue;
            }
            distance += GeographicDistance.Kilometers(start, end);
            if (distance >= target) return (first, i);
        }
        return null;
    }
}
