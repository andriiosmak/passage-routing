namespace Passage.Routing.Coastal;

// Selects the server-side rollout state without changing the public route contract.
internal static class OpenSeaClearanceConfiguration
{
    // Supported server-side rollout values.
    internal enum ModeValue { Off, Shadow, Enabled }

    internal static ModeValue Mode
    {
        get
        {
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
