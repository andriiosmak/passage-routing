using Passage.Routing.Coastal;

namespace Passage.Routing.Algorithms;

internal static class RoutePublication
{
    internal static RouteCalculation Select(Func<RouteCalculation> select, CancellationToken caller)
    {
        try
        {
            var selected = select();
            caller.ThrowIfCancellationRequested();
            return selected;
        }
        catch (OperationCanceledException error) when (caller.IsCancellationRequested && error.CancellationToken != caller)
        {
            throw new OperationCanceledException("Route calculation cancelled by caller.", error, caller);
        }
    }

    internal static void Observe(Action<CancellationToken> inspect, CancellationToken caller, TimeSpan remaining)
    {
        using var observation = CancellationTokenSource.CreateLinkedTokenSource(caller);
        observation.CancelAfter(remaining);
        try
        {
            inspect(observation.Token);
        }
        catch (OperationCanceledException) when (observation.IsCancellationRequested && !caller.IsCancellationRequested)
        {
            OpenSeaClearanceDiagnostics.Record("shadow-timeout");
        }
        catch (OperationCanceledException error) when (caller.IsCancellationRequested && error.CancellationToken != caller)
        {
            throw new OperationCanceledException("Observation cancelled by caller.", error, caller);
        }
    }

    internal static RouteCalculation Publish(RouteCalculation selected, CancellationToken caller)
    {
        caller.ThrowIfCancellationRequested();
        OpenSeaClearanceDiagnostics.Record(selected.ValidationUncertain ? "published-uncertain" : "published-clear",
            details: selected.PublicStatus.ToString());
        return selected;
    }
}
