using NetTopologySuite.IO;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using System.Diagnostics;
using Xunit;

namespace Passage.Routing.Tests;

// Checks strict reuse of the bounded pathfinder with synthetic islands and disconnected water.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class StrictCoordinateSearchTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Strict_search_detours_around_an_island_and_keeps_every_shortcut_clear()
    {
        var geography = new StrictGeography([new WKTReader().Read("POLYGON ((0 0, 0.1 0, 0.1 0.1, 0 0.1, 0 0))")]);
        var start = new GeoPoint(0.05, -0.1);
        var end = new GeoPoint(0.05, 0.2);
        Assert.Equal(GeographicPlacement.Water, geography.Classify(start));
        Assert.Equal(GeographicPlacement.Water, geography.Classify(end));
        Assert.False(geography.CanTravel(start, end));

        var route = new CoastalPathFinder(geography).Find(start, end, default);

        Assert.Equal(start, route[0]);
        Assert.Equal(end, route[^1]);
        Assert.True(route.Count > 2);
        for (var index = 1; index < route.Count; index++)
        {
            Assert.Equal(GeographicPlacement.Water, geography.Classify(route[index]));
            Assert.True(geography.CanTravel(route[index - 1], route[index]));
        }
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Strict_search_does_not_connect_a_lake_through_its_land_boundary()
    {
        var geography = new StrictGeography([new WKTReader().Read("POLYGON ((0 0, 2 0, 2 2, 0 2, 0 0), (0.5 0.5, 1.5 0.5, 1.5 1.5, 0.5 1.5, 0.5 0.5))")]);
        var start = new GeoPoint(1, 1);
        var end = new GeoPoint(1, 3);
        Assert.Equal(GeographicPlacement.Water, geography.Classify(start));
        Assert.Equal(GeographicPlacement.Water, geography.Classify(end));

        var failure = Assert.Throws<MaritimeRouteUnavailableException>(() => new CoastalPathFinder(geography).Find(start, end, default));

        Assert.Equal(MaritimeRouteFailure.NoPath, failure.Reason);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Strict_repair_respects_the_remaining_voyage_calculation_budget()
    {
        var alreadyExhausted = Stopwatch.GetTimestamp() - 8 * Stopwatch.Frequency;
        var failure = Assert.Throws<MaritimeRouteUnavailableException>(
            () => StrictCoordinateRouteRefiner.Refine([new(-30, -140), new(-30, -139)], default, alreadyExhausted)
        );
        Assert.Equal(MaritimeRouteFailure.ValidationUncertain, failure.Reason);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Strict_repair_preserves_cancellation_instead_of_reporting_geographic_failure()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => StrictCoordinateRouteRefiner.Refine([new(-30, -140), new(-30, -139)], cancellation.Token));
    }
}
