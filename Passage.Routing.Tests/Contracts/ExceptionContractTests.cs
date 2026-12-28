using Passage.Routing.Algorithms;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Xunit;

namespace Passage.Routing.Tests;

[Trait("Category", "Contracts")]
[Trait("Suite", "Exceptions")]
public sealed class ExceptionContractTests
{
    [Theory]
    [InlineData("{} ", 0)]
    [InlineData("{\"AUSYD\":[180,90]}", 1)]
    [InlineData("{\"AUSYD\":[-180,-90]}", 1)]
    public void Valid_directory_boundaries(string json, int count)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        Assert.Equal(count, PortDirectory.Parse(stream).Count);
    }

    [Theory]
    [InlineData("{\"AUSYD\":[1,2],\"AUSYD\":[2,3]}")]
    [InlineData("{\"ausyd\":[1,2]}")]
    [InlineData("{\"AUSYD\":[1]}")]
    [InlineData("{\"AUSYD\":[null,2]}")]
    [InlineData("{\"AUSYD\":[181,2]}")]
    [InlineData("{\"AUSYD\":[-181,2]}")]
    [InlineData("{\"AUSYD\":[1,91]}")]
    [InlineData("{\"AUSYD\":[1,-91]}")]
    [InlineData("{\"AUSYD\":[1e999,2]}")]
    public void Invalid_directory_is_rejected_before_publication(string json)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        Assert.Throws<InvalidDataException>(() => PortDirectory.Parse(stream));
        Assert.Equal(RouteStop.Port(-33.854167, 151.2), RouteStop.Port("AUSYD"));
    }

    [Fact]
    public void Publication_distinguishes_observer_deadline_from_request_and_preserves_original_token()
    {
        using var caller = new CancellationTokenSource();
        var selected = new RouteCalculation([new(-30, -139), new(-30, -138)], 52);
        using var scope = OpenSeaClearanceDiagnostics.BeginCase("publication-contract");
        RoutePublication.Observe(token =>
        {
            Assert.True(token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5)));
            token.ThrowIfCancellationRequested();
        }, caller.Token, TimeSpan.Zero);
        Assert.Equal("shadow-timeout", Assert.Single(OpenSeaClearanceDiagnostics.CurrentEvents).Decision);
        Assert.Same(selected, RoutePublication.Publish(selected, caller.Token));
        var child = Assert.Throws<OperationCanceledException>(() => RoutePublication.Observe(token =>
        {
            caller.Cancel();
            token.ThrowIfCancellationRequested();
        }, caller.Token, Timeout.InfiniteTimeSpan));
        Assert.Equal(caller.Token, child.CancellationToken);
        var stopped = Assert.Throws<OperationCanceledException>(() =>
            RoutePublication.Select(() => throw new OperationCanceledException(new CancellationToken(true)), caller.Token));
        Assert.Equal(caller.Token, stopped.CancellationToken);
        Assert.Equal(caller.Token, Assert.Throws<OperationCanceledException>(() =>
            RoutePublication.Select(() => selected, caller.Token)).CancellationToken);
        Assert.Throws<OperationCanceledException>(() => RoutePublication.Publish(selected, caller.Token));
        Assert.Single(OpenSeaClearanceDiagnostics.CurrentEvents, step => step.Decision == "published-clear");

    }

    [Fact]
    public void Stored_stop_kind_survives_round_trip_without_changing_legacy_flags()
    {
        var exact = RouteStop.Coordinate(46.3, 30.65);
        var port = RouteStop.Port(46.3, 30.65, "UAILK");
        var serialized = System.Text.Json.JsonSerializer.Serialize(new[] { exact, port });
        Assert.Equal(new[] { exact, port }, System.Text.Json.JsonSerializer.Deserialize<RouteStop[]>(serialized));
        var legacy = System.Text.Json.JsonSerializer.Serialize(exact.Position with { IsCoordinateEndpoint = true });
        Assert.DoesNotContain("IsCoordinateEndpoint", legacy);
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<RouteStop>("""{"Position":{"Latitude":1,"Longitude":2}}"""));
        Assert.Equal(7, (int)MaritimeRouteFailure.CalculationUnavailable);
        Assert.Throws<ArgumentNullException>(() => PassageRoutingServiceCollectionExtensions.AddPassageRouting(null!));
        Assert.Equal(RouteValidationStatus.Unknown,
            System.Text.Json.JsonSerializer.Deserialize<MaritimeRouteResult>("""{"Points":[],"DistanceNauticalMiles":0}""")!.ValidationStatus);
    }

    [Fact]
    public void Every_failure_reason_requires_review() =>
        Assert.Equal(new[] { "InsufficientStops", "CannotSnap", "SameNetworkVertex", "NoPath",
            "EndpointOnLand", "PointOnLand", "ValidationUncertain", "CalculationUnavailable" },
            Enum.GetNames<MaritimeRouteFailure>());

    [Theory]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity, 0)]
    [InlineData(90.00001, 0)]
    [InlineData(-90.00001, 0)]
    [InlineData(0, 180.00001)]
    [InlineData(0, -180.00001)]
    public async Task Invalid_middle_stop_is_rejected_by_both_entry_points(double latitude, double longitude)
    {
        var service = MaritimeRouteService.CreateDefault();
        var first = RouteStop.Coordinate(-30, -140);
        var last = RouteStop.Coordinate(-30, -139);
        var invalid = RouteStop.Coordinate(latitude, longitude);
        Assert.Equal("stops", Assert.Throws<ArgumentException>(() =>
            service.CalculateRoute([first, invalid, last])).ParamName);
        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetRouteAsync([first.Position, invalid.Position, last.Position], default));
        Assert.Equal("stops", error.ParamName);
    }

    [Fact]
    public async Task Cancellation_precedes_validation_and_preserves_the_token()
    {
        var service = MaritimeRouteService.CreateDefault();
        using var source = new CancellationTokenSource();
        source.Cancel();
        var error = Assert.Throws<OperationCanceledException>(() => service.CalculateRoute([], source.Token));
        Assert.Equal(source.Token, error.CancellationToken);
        var legacy = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetRouteAsync([], source.Token));
        Assert.Equal(source.Token, legacy.CancellationToken);
        Assert.Equal("stops", Assert.Throws<ArgumentNullException>(() => service.CalculateRoute(null!)).ParamName);
        Assert.Equal("stops", (await Assert.ThrowsAsync<ArgumentNullException>(() =>
            service.GetRouteAsync(null!, default))).ParamName);
        var start = RouteStop.Coordinate(-30, -140);
        Assert.Equal("stops", Assert.Throws<ArgumentException>(() =>
            service.CalculateRoute([start, start with { Kind = (RouteStopKind)999 }])).ParamName);
        Assert.True(service.CalculateRoute([start, RouteStop.Coordinate(-30, -139)]).DistanceNauticalMiles > 0);
    }
}
