using Passage.Routing.Algorithms;
using Passage.Routing.Network;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

// Captures the Menai Strait shortcut and duplicated offshore turn in the reported voyage.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class OptionalChannelTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Keppel_and_Kiel_use_checked_water_through_Suez(bool reverse)
    {
        GeoPoint[] stops = [new(1.2655, 103.837), new(54.3284, 10.1499)];
        if (reverse) Array.Reverse(stops);
        var router = MaritimeRouteService.CreateIndexedDefault();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var result = await router.GetRouteAsync(stops, deadline.Token);
        Assert.False(result.ValidationUncertain);
        Assert.Contains(result.Points, point => point.Latitude is > 30 and < 30.4 && point.Longitude is > 32.3 and < 32.65);
        Assert.Contains(result.Points, point => point.Latitude is > 30.9 and < 31.3 && point.Longitude is > 32.2 and < 32.5);
        Assert.DoesNotContain(result.Points, point => point.Latitude < -30);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task New_York_to_San_Francisco_uses_the_checked_Panama_Canal(bool reverse)
    {
        GeoPoint[] stops = [new(40.7, -74.016667), new(37.816667, -122.416667)];
        if (reverse) Array.Reverse(stops);
        var router = MaritimeRouteService.CreateIndexedDefault(warnOnLandIntersection: true);
        var result = await router.GetRouteAsync(stops, default);
        Assert.InRange(result.DistanceNauticalMiles!.Value, 5000, 6000);
        Assert.Contains(result.Points, p => p.Latitude is > 9.2 and < 9.3 && p.Longitude is > -79.95 and < -79.9);
        Assert.Contains(result.Points, p => p.Latitude is > 8.94 and < 9.05 && p.Longitude is > -79.65 and < -79.55);
        Assert.False(result.ValidationUncertain);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(79.99, false)]
    [InlineData(80, false)]
    [InlineData(80.01, true)]
    [InlineData(110, true)]
    public void Channel_must_save_at_least_one_fifth_of_the_open_route(double distance, bool bypass)
    {
        var shortcut = new RouteCalculation([], distance);
        var outside = new RouteCalculation([], 100);
        Assert.Equal(bypass, OptionalChannel.PreferBypass(shortcut, outside));
        Assert.False(OptionalChannel.PreferBypass(shortcut, outside with { ValidationUncertain = true }));
        Assert.True(OptionalChannel.PreferBypass(shortcut with { ValidationUncertain = true }, outside));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Required_channel_is_preserved_and_parallel_open_path_survives_graph_compaction()
    {
        GeoPoint start = new(0, 0), gate = new(0, 1), end = new(0, 2), outside = new(.2, 1);
        GeoPoint[] direct = [start, gate, end];
        NetworkLine canal = new(direct, "kiel");
        var required = MaritimeGraphBuilder.Build([canal]);
        Assert.Null(OptionalChannel.FindBypass(required, direct, default));
        GeoPoint[] open = [start, outside, end];
        var optional = MaritimeGraphBuilder.Build([canal, new(open, null)]);
        Assert.Equal(open, OptionalChannel.FindBypass(optional, direct, default));
        Assert.Equal(open.Reverse(), OptionalChannel.FindBypass(optional, direct.Reverse().ToArray(), default));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Excursions_are_removed_without_cutting_a_required_waypoint()
    {
        GeoPoint a = new(1, 2), b = new(2, 3), c = new(2, 4), d = new(3, 4);
        GeoPoint[] loop = [a, b, c, b, d];
        Assert.Equal(new[] { a, b, d }, OptionalChannel.RemoveLoops(loop, new HashSet<GeoPoint> { a, d }));
        Assert.Equal(loop, OptionalChannel.RemoveLoops(loop, new HashSet<GeoPoint> { c }));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Antwerp_Liverpool_rounds_Anglesey_without_retracing_Colwyn_Bay(bool reverse)
    {
        GeoPoint[] stops = [new(51.3501, 4.265278), new(53.416667, -3)];
        if (reverse) Array.Reverse(stops);
        var router = MaritimeRouteService.CreateIndexedDefault(warnOnLandIntersection: true, compareAlternativeRoutes: true);
        var result = await router.GetRouteAsync(stops, default);
        var water = result.Points.Where(p => !p.IsPortReference).ToArray();
        Assert.False(result.ValidationUncertain);
        Assert.Equal(water.Length, water.Distinct().Count());
        Assert.Contains(water, p => p.Latitude > 53.43 && p.Longitude < -4.3);
        Assert.DoesNotContain(water, p => p.Latitude is > 53.05 and < 53.33 && p.Longitude is > -4.5 and < -3.8);
        var shore = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared).ForSearch();
        foreach (var (a, b) in water.Zip(water.Skip(1)).Where(pair => Math.Max(pair.First.Latitude, pair.Second.Latitude) > 52))
        {
            // Require the full offshore margin around Anglesey up to the Liverpool approach.
            var clearance = Math.Min(a.Longitude, b.Longitude) < -4 ? 18.52 : 0;
            Assert.True(shore.IsClear(a, b, clearance, default), $"Insufficient clearance at {a} to {b}");
        }
    }
}
