namespace Passage.Routing.Coastal;

// Selects the server-side rollout state without changing the public route contract.
internal static class OpenSeaClearanceConfiguration
{
    // Supported server-side rollout values.
    internal enum ModeValue { Off, Shadow, Enabled }

    internal sealed record Policy(ModeValue Mode, bool RequireGlobalRoute, GlobalLandReference? Index)
    {
        internal static Policy Capture(bool strict)
        {
            var mode = OpenSeaClearanceConfiguration.Mode;
            return new(mode, OpenSeaClearanceConfiguration.RequireGlobalRoute(strict),
                mode == ModeValue.Off ? null : GlobalLandReference.Shared);
        }
    }

    private static readonly AsyncLocal<Policy?> Current = new();
    internal static IDisposable Apply(Policy policy)
    {
        var previous = Current.Value;
        Current.Value = policy;
        return new Restore(previous);
    }

    private sealed class Restore(Policy? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }

    internal static bool RequiresCheckedResult(bool strict) =>
        Current.Value?.RequireGlobalRoute ?? RequireGlobalRoute(strict);

    internal static GlobalLandReference? Reference => Current.Value is { } policy ? policy.Index : GlobalLandReference.Shared;
    internal static GlobalLandReference? RoutingIndex =>
        Mode == ModeValue.Enabled ? Reference : null;

    internal static bool RequireGlobalRoute(bool strict) =>
        strict || Environment.GetEnvironmentVariable("PASSAGE_REQUIRE_GLOBAL_ROUTE") == "1";

    internal static void RequireEnabled()
    {
        if (Mode != ModeValue.Enabled)
            throw new InvalidOperationException("Indexed routing requires Enabled clearance mode.");
    }

    internal static ModeValue Mode
    {
        get
        {
            if (Current.Value is { } captured) return captured.Mode;
            var configured = Environment.GetEnvironmentVariable("PASSAGE_OPEN_SEA_CLEARANCE_MODE");
            return Resolve(configured);
        }
    }

    internal static ModeValue Resolve(string? configured)
    {
        return Enum.TryParse<ModeValue>(configured, true, out var value) && Enum.GetName(value) is not null
                ? value : ModeValue.Enabled;
    }
}
