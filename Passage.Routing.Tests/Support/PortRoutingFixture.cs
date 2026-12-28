using Xunit;

namespace Passage.Routing.Tests;

// Each xUnit process initializes the shared geography before its first timed route.
[CollectionDefinition(nameof(WarmedRoutingCollection))]
public sealed class WarmedRoutingCollection : ICollectionFixture<PortRoutingFixture>
{
}

// Legacy warmed startup for compatibility cases. Indexed controls exercise verified provisioning.
public sealed class PortRoutingFixture
{
    private static readonly Lazy<MaritimeRouteService> Router = new(MaritimeRouteService.CreateWarmedDefault);

    public PortRoutingFixture() => _ = Router.Value;

    public MaritimeRouteService Service => Router.Value;
}
