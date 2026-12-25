namespace Passage.Routing.Tests;

// Use the same startup path as the API before timing each port calculation.
public sealed class PortRoutingFixture
{
    public MaritimeRouteService Service { get; } = MaritimeRouteService.CreateWarmedDefault();
}
