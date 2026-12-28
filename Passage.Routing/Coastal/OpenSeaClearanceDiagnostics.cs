using System.Threading;
using Passage.Routing.Contracts;

namespace Passage.Routing.Coastal;

// Correlates route-level clearance decisions with an optional audit case.
internal static class OpenSeaClearanceDiagnostics
{
    private static readonly AsyncLocal<CaseScope?> ActiveScope = new();

    [System.Diagnostics.Conditional("PASSAGE_CLEARANCE_TRACE")]
    internal static void Trace(string message)
    {
        // Only expose the stage. Raw messages may include positions and local paths.
        Record("diagnostic", details: message.Split(' ', 3).FirstOrDefault());
    }

    internal static string? CurrentCaseId => ActiveScope.Value?.CaseId;

    internal static IReadOnlyList<DecisionEvent> CurrentEvents => ActiveScope.Value?.Events ?? [];

    internal static IDisposable BeginCase(string caseId)
    {
        var scope = new CaseScope(caseId, ActiveScope.Value);
        ActiveScope.Value = scope;
        return scope;
    }

    internal static void Record(
        string decision,
        string? fallbackReason = null,
        string? details = null,
        IReadOnlyList<GeoPoint>? geometry = null
    ) {
        if (ActiveScope.Value is not { } audit || (audit.Events.Count >= 128 && !decision.StartsWith("published-", StringComparison.Ordinal))) return;
        audit.Events.Add(
            new DecisionEvent(
                audit.CaseId,
                decision,
                fallbackReason,
                details,
                geometry
            )
        );
    }

    // Represents one structured clearance decision from a route calculation.
    internal sealed record DecisionEvent(
        string CaseId,
        string Decision,
        string? FallbackReason,
        string? Details,
        IReadOnlyList<GeoPoint>? Geometry
    );

    private sealed class CaseScope(string caseId, CaseScope? previous) : IDisposable
    {
        internal string CaseId { get; } = caseId;

        internal List<DecisionEvent> Events { get; } = [];

        public void Dispose()
        {
            ActiveScope.Value = previous;
        }
    }
}
