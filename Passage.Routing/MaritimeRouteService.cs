using Passage.Routing.Approaches;
using Passage.Routing.Algorithms;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Network;

namespace Passage.Routing;

// Generates ordered multi-stop maritime network routes using native C# only.
public sealed class MaritimeRouteService : IMaritimeRouteService
{
    private readonly RouteCalculator calculator;
    private readonly bool indexed;
    private readonly bool warnings;

    // Prefer a deployed database, then provision the per-user cache.
    public static Task<MaritimeRouteService> CreateAsync(CancellationToken cancellationToken = default) =>
        CreateAsync(compareAlternativeRoutes: false, cancellationToken);

    /// <summary>Opt in to comparing a successful route with a channel bypass.</summary>
    public static Task<MaritimeRouteService> CreateAsync(bool compareAlternativeRoutes, CancellationToken cancellationToken = default) =>
        CreateWithPublishedIndexAsync(null, cancellationToken, compareAlternativeRoutes);

    internal static async Task<MaritimeRouteService> CreateWithPublishedIndexAsync(
        string? deploymentOverride, CancellationToken cancellationToken = default, bool compareAlternativeRoutes = false)
    {
        OpenSeaClearanceConfiguration.RequireEnabled();
        var (path, hash) = await ShorelineCache.PrepareAsync(
            ShorelineCache.DefaultDirectory,
            cancellationToken: cancellationToken,
            preferPublished: true, deploymentOverride: deploymentOverride
        );
        GlobalLandReference.Register(path, hash);
        PortDirectory.WarmUp();
        return CreateIndexedDefault(false, compareAlternativeRoutes);
    }

    public static Task<MaritimeRouteService> CreateIndexedDefaultAsync(
        string cacheDirectory, bool allowDownload = true, CancellationToken cancellationToken = default
    ) => CreateIndexedDefaultAsync(cacheDirectory, allowDownload, cancellationToken, compareAlternativeRoutes: false);

    public static async Task<MaritimeRouteService> CreateIndexedDefaultAsync(
        string cacheDirectory,
        bool allowDownload,
        CancellationToken cancellationToken,
        bool compareAlternativeRoutes
    ) {
        OpenSeaClearanceConfiguration.RequireEnabled();
        await GlobalLandIndex.PrepareAsync(cacheDirectory, allowDownload, cancellationToken: cancellationToken);
        return CreateIndexedDefault(false, compareAlternativeRoutes);
    }

    internal MaritimeRouteService(MaritimeNetwork network, bool requireGlobalIndex = false, bool warnOnLandIntersection = false, bool compareAlternativeRoutes = false)
    {
        indexed = requireGlobalIndex;
        warnings = warnOnLandIntersection;
        calculator = new RouteCalculator(network, requireGlobalIndex, warnOnLandIntersection)
        {
            CompareAlternativeRoutes = compareAlternativeRoutes,
            Policy = OpenSeaClearanceConfiguration.Policy.Capture(requireGlobalIndex)
        };
    }

    // Creates a calculator using the bundled production network and geography.
    public static MaritimeRouteService CreateDefault() => CreateDefault(compareAlternativeRoutes: false);

    public static MaritimeRouteService CreateDefault(bool compareAlternativeRoutes)
    {
        var network = MaritimeNetworkLoader.LoadDefault();
        // Every calculation needs this shared geography. Load it before callers
        // start a request deadline, including the first mixed port/GPS route.
        _ = StrictGeography.Shared;
        return new MaritimeRouteService(network, compareAlternativeRoutes: compareAlternativeRoutes);
    }

    // API hosts must validate the shoreline before accepting or caching any voyage.
    public static MaritimeRouteService CreateIndexedDefault(bool warnOnLandIntersection = false) =>
        CreateIndexedDefault(warnOnLandIntersection, compareAlternativeRoutes: false);

    public static MaritimeRouteService CreateIndexedDefault(bool warnOnLandIntersection, bool compareAlternativeRoutes)
    {
        if (OpenSeaClearanceConfiguration.Mode != OpenSeaClearanceConfiguration.ModeValue.Enabled ||
            GlobalLandReference.Shared is null)
        {
            throw new InvalidOperationException("Routing requires the enabled, checksum-verified global shoreline index.");
        }
        _ = StrictGeography.Shared;
        return new MaritimeRouteService(
            MaritimeNetworkLoader.LoadDefault(),
            requireGlobalIndex: true,
            warnOnLandIntersection: warnOnLandIntersection,
            compareAlternativeRoutes: compareAlternativeRoutes
        );
    }

    // Initialize the shared route data before the host accepts its first voyage.
    public static MaritimeRouteService CreateWarmedDefault() => CreateWarmedDefault(compareAlternativeRoutes: false);

    public static MaritimeRouteService CreateWarmedDefault(bool compareAlternativeRoutes)
    {
        var service = CreateDefault(compareAlternativeRoutes);
        if (OpenSeaClearanceConfiguration.Mode != OpenSeaClearanceConfiguration.ModeValue.Off)
        {
            _ = GlobalLandReference.Shared;
        }
        return service;
    }

    /// <summary>Identity for consumer caches using the currently registered shoreline and policy.</summary>
    public string ValidationIdentity => string.Join("/", RoutingData.EngineVersion, RoutingData.Version,
        MaritimeGeography.ValidationVersion, indexed, warnings, calculator.Policy!.Mode, calculator.Policy.RequireGlobalRoute,
        calculator.Policy.Index?.VerifiedDigest ?? "regional", calculator.CompareAlternativeRoutes ? "compare" : "first");

    // Calculates independent water legs. Each leg preserves exact coordinate stops and may anchor ports.
    public CalculatedRoute CalculateRoute(IReadOnlyList<RouteStop> stops, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RouteInputValidation.RequireStops(stops);
        var requested = stops.ToArray();
        var inputs = new ResolvedRouteStop[requested.Length];
        for (var index = 0; index < requested.Length; index++)
        {
            var stop = requested[index];
            if (stop is null || !RouteInputValidation.IsValidPosition(stop.Position) || stop.Position.IsCoordinateEndpoint ||
                !Enum.IsDefined(stop.Kind))
            {
                throw new ArgumentException("Route stops require a plain geographic position and a valid endpoint kind.", nameof(stops));
            }
            inputs[index] = ResolvedRouteStop.Resolve(stop);
        }
        var legs = new List<RouteLeg>(inputs.Length - 1);
        for (var i = 1; i < inputs.Length; i++)
        {
            var result = calculator.Calculate([inputs[i - 1], inputs[i]], cancellationToken);
            var water = result.WaterPoints;
            if (water.Count < 2 || result.DistanceNauticalMiles is not > 0)
            {
                throw new MaritimeRouteUnavailableException(MaritimeRouteFailure.NoPath);
            }
            legs.Add(new(inputs[i - 1].Requested!, inputs[i].Requested!, water, result.DistanceNauticalMiles) {
                ValidationUncertain = result.ValidationUncertain,
                ValidationStatus = result.PublicStatus
            });
        }
        return new(legs.AsReadOnly(), legs.Sum(leg => leg.DistanceNauticalMiles), RoutingData.Version);
    }

    // Compatibility contract for existing consumers that persist schematic directory markers.
    public Task<MaritimeRouteResult> GetRouteAsync(IReadOnlyList<GeoPoint> stops, CancellationToken cancellationToken) =>
        Task.FromResult(CalculateLegacyRoute(stops, cancellationToken));

    private MaritimeRouteResult CalculateLegacyRoute(IReadOnlyList<GeoPoint> stops, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(stops);
        var inputs = stops.ToArray();
        RouteInputValidation.ValidateLegacyStops(inputs);
        var resolved = inputs.Select(point => new ResolvedRouteStop(point with { IsCoordinateEndpoint = false }, point.IsCoordinateEndpoint)).ToArray();
        var result = calculator.Calculate(resolved, cancellationToken);
        return new MaritimeRouteResult(result.Points, result.DistanceNauticalMiles)
        {
            ValidationUncertain = result.ValidationUncertain,
            ValidationStatus = result.PublicStatus
        };
    }
}
