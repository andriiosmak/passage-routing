using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;

namespace Passage.Routing.Algorithms;

internal readonly record struct RouteAssessment(int Intersections, int MissingCoverage, double OverlapKilometers)
{
    internal RouteValidationStatus Status => Intersections > 0
        ? RouteValidationStatus.LandConflict
        : MissingCoverage > 0 ? RouteValidationStatus.IncompleteCoverage : RouteValidationStatus.IndexedClear;

    internal bool IsClear => Intersections == 0 && MissingCoverage == 0;

    // Even diagnostic callers need complete coverage before they can opt into a land warning.
    internal void RequirePublishable(bool allowLandWarning)
    {
        if (MissingCoverage > 0 || (Intersections > 0 && !allowLandWarning))
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
    }

    internal static RouteAssessment From((int Intersections, int Unavailable, double OverlapKilometers) result) =>
        new(result.Intersections, result.Unavailable, result.OverlapKilometers);
}
