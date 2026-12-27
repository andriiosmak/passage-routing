using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using System.Diagnostics;

namespace Passage.Routing.Coastal;

// Repairs a rejected route from an exact coordinate using the bounded strict-water search.
internal static class StrictCoordinateRouteRefiner
{
    private const double MaximumLocalRepairKilometers = 100;
    private const int CandidateHintStride = 4;
    private static readonly TimeSpan LocalRepairBudget = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FineRepairBudget = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan OptionalRepairDeadline = TimeSpan.FromSeconds(7.5);

    internal static IReadOnlyList<GeoPoint> Refine(IReadOnlyList<GeoPoint> candidate, CancellationToken token, long? routeStarted = null,
        Action<CancellationTokenSource, TimeSpan>? schedule = null)
    {
        token.ThrowIfCancellationRequested();
        var started = routeStarted ?? Stopwatch.GetTimestamp();
        var geography = StrictGeography.Shared;
        var available = OptionalRepairDeadline - Stopwatch.GetElapsedTime(started);
        if (available <= TimeSpan.Zero)
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        if (schedule is null) deadline.CancelAfter(available);
        else schedule(deadline, available);
        try
        {
            return RefineCore(candidate, geography, new CoastalPathFinder(geography), deadline.Token);
        }
        catch (MaritimeRouteUnavailableException exception) when (exception.Reason == MaritimeRouteFailure.ValidationUncertain)
        {
            // Try finer grids only for a route the established strict repair could not complete.
            // Preserve previously checked approaches and reserve time for the final validation.
            if (deadline.IsCancellationRequested)
            {
                token.ThrowIfCancellationRequested();
                throw;
            }
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            budget.CancelAfter(FineRepairBudget);
            try
            {
                return RefineCore(candidate, geography, new CoastalPathFinder(geography, fineHarbours: true), budget.Token);
            }
            catch (MaritimeRouteUnavailableException)
            {
                // Retain the original strict failure when the finer route is unavailable.
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // The optional fine-grid search exhausted its budget.
            }
            throw;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
        }
    }

    private static IReadOnlyList<GeoPoint> RefineCore(
        IReadOnlyList<GeoPoint> candidate,
        StrictGeography geography,
        CoastalPathFinder pathfinder,
        CancellationToken token
    ) {
        var port = candidate[^1];
        // Preserve the terminal water anchor and any separate directory marker.
        var endIndex = candidate.Count - (port.IsPortReference ? 2 : 1);

        // Retain the checked part of the original route when a local gap can be repaired.
        // In particular, a rejected departure leg should not discard a valid ocean leg and port approach.
        using (var localBudget = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            localBudget.CancelAfter(LocalRepairBudget);
            try
            {
                if (TryRepairLocalGaps(candidate, endIndex, geography, pathfinder, localBudget.Token) is { } repaired)
                {
                    if (endIndex < candidate.Count - 1)
                    {
                        repaired.Add(port with { IsPortReference = true });
                    }
                    return repaired;
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // Leave the remainder of the calculation budget for the alternate candidate search.
            }
        }

        var result = new List<GeoPoint> { candidate[0] };
        var triedLocalDeparture = false;
        // Network vertices are hints. Skip uncertain hints and check the entire connection to the next one.
        for (var index = 1; index <= endIndex; index++)
        {
            token.ThrowIfCancellationRequested();
            if (index < endIndex && index % CandidateHintStride != 0 && result.Count > 1)
            {
                continue;
            }
            var point = candidate[index];
            if (index < endIndex && point == result[^1])
            {
                continue;
            }
            if (geography.ClassifyExact(point) != GeographicPlacement.Water)
            {
                continue;
            }
            if (index < endIndex)
            {
                if (geography.CanTravel(result[^1], point, token))
                {
                    result.Add(point);
                }
                else if (!triedLocalDeparture && result.Count == 1 && GeographicDistance.Kilometers(result[0], point) <= MaximumLocalRepairKilometers)
                {
                    // Escape a local bank before handing the remaining distance back to the shipping-network hints.
                    triedLocalDeparture = true;
                    try
                    {
                        result.AddRange(pathfinder.Find(result[0], point, token).Skip(1));
                    }
                    catch (MaritimeRouteUnavailableException)
                    {
                        // Later hints may still provide a checked connection.
                    }
                }
                continue;
            }
            // Keep the harbour approach intact. A nearby offshore hint is not a terminal anchor.
            try
            {
                result.AddRange(pathfinder.Find(result[^1], point, token).Skip(1));
            }
            catch (MaritimeRouteUnavailableException)
            {
                // Failure to repair the candidate does not prove the water network is disconnected.
                throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
            }
        }

        if (result[^1] != candidate[endIndex])
        {
            throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.ValidationUncertain);
        }
        if (endIndex < candidate.Count - 1)
        {
            result.Add(port with { IsPortReference = true });
        }
        return result;
    }

    private static List<GeoPoint>? TryRepairLocalGaps(
        IReadOnlyList<GeoPoint> candidate,
        int endIndex,
        StrictGeography geography,
        CoastalPathFinder pathfinder,
        CancellationToken token
    ) {
        var result = new List<GeoPoint> { candidate[0] };
        for (var index = 1; index <= endIndex; index++)
        {
            var point = candidate[index];
            if (!point.IsPortReference && geography.CanTravel(result[^1], point, token))
            {
                result.Add(point);
                continue;
            }

            // Rejoin an adjacent water run and leave the checked remainder of the route in place.
            var lastTarget = Math.Min(endIndex, index + CandidateHintStride);
            var target = index;
            for (; target <= lastTarget; target++)
            {
                token.ThrowIfCancellationRequested();
                point = candidate[target];
                if (point.IsPortReference || (target != index && GeographicDistance.Kilometers(result[^1], point) > MaximumLocalRepairKilometers) ||
                    geography.ClassifyExact(point) != GeographicPlacement.Water)
                {
                    continue;
                }
                try
                {
                    var finder = target > index ? new CoastalPathFinder(geography, fineHarbours: true) : pathfinder;
                    result.AddRange(finder.Find(result[^1], point, token).Skip(1));
                    index = target;
                    break;
                }
                catch (MaritimeRouteUnavailableException)
                {
                    // A later point may provide a connection around the same obstruction.
                }
            }
            if (target > lastTarget)
            {
                return null;
            }
        }
        return result;
    }
}
