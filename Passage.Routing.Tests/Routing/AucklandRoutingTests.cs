using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

// Verifies the production Auckland approach and route symmetry.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class AucklandRoutingTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Auckland_and_Tauranga_have_a_nonzero_reversible_network_route()
    {
        var service = MaritimeRouteService.CreateDefault();
        GeoPoint auckland = new(-36.83851, 174.77164);
        GeoPoint tauranga = new(-37.633333, 176.166667);
        var forward = await service.GetRouteAsync([auckland, tauranga], default);
        var reverse = await service.GetRouteAsync([tauranga, auckland], default);
        Assert.True(forward.Points.Count >= 2);
        Assert.NotEqual(forward.Points[0], forward.Points[^1]);
        Assert.True(forward.DistanceNauticalMiles > 0);
        Assert.Equal(forward.DistanceNauticalMiles!.Value, reverse.DistanceNauticalMiles!.Value, 6);
        Assert.Equal(forward.Points.Reverse(), reverse.Points);
        var rangitotoChannel = new GeoPoint(-36.779, 174.82);
        Assert.Contains(rangitotoChannel, forward.Points);
        Assert.Contains(rangitotoChannel, reverse.Points);
    }
}
