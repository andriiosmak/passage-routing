using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

// Protect the required inland canal and the exposed offshore route to the Mersey.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class LiverpoolApproachTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Liverpool_via_canal_or_open_sea(bool inland, bool reverse)
    {
        GeoPoint[] stops = [inland ? new(53.483333, -2.266667) : new(50.9, -1.4), new(53.416667, -3)];
        if (reverse) Array.Reverse(stops);
        var router = MaritimeRouteService.CreateIndexedDefault(warnOnLandIntersection: true);
        _ = StrictGeography.Shared;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var result = await router.GetRouteAsync(stops, deadline.Token);
        var water = result.Points.Where(p => !p.IsPortReference).ToArray();
        if (reverse) Array.Reverse(water);
        Assert.InRange(water[^1].Latitude, 53.40, 53.43);
        if (inland)
        {
            Assert.InRange(water[0].Longitude, -2.29, -2.25);
            Assert.Contains(water, p => p.Latitude is > 53.32 and < 53.325 && p.Longitude is > -2.95 and < -2.94);
            Assert.InRange(result.DistanceNauticalMiles!.Value, 32, 45);
        }
        else
        {
            Assert.InRange(water[0].Latitude, 50.88, 50.90);
            Assert.Contains(water, p => p.Longitude < -5.9);
            Assert.Contains(water, p => p.Latitude > 53.43 && p.Longitude < -4.3);
        }
        var shore = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared).ForSearch();
        foreach (var (a, b) in water.Zip(water.Skip(1)))
        {
            // Exclude only the Solent and Mersey approaches. Check entire offshore chords.
            var west = Math.Min(a.Longitude, b.Longitude);
            var exposed = !inland && (west < -3.6 || (west < -2.4 && Math.Min(a.Latitude, b.Latitude) < 53.4));
            Assert.True(shore.IsClear(a, b, exposed ? 18.52 : 0, default), $"{a} to {b}");
        }
        Assert.False(result.ValidationUncertain);
    }
}
