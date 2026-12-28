using System.Text.Json;
using System.Buffers.Binary;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite.Geometries;
using Passage.Routing.Algorithms;
using Passage.Routing.Approaches;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

[Trait("Category", "Contracts")]
[Trait("Suite", "Exceptions")]
public sealed class FailureBoundaryTests
{
    [Theory]
    [InlineData("unknown", """{"operation":"unknown"}""")]
    [InlineData("remove", """{"operation":"removeLine","before":[[1,0],[2,0]]}""")]
    [InlineData("missing", """{"operation":"replacePassage","passage":"absent"}""")]
    [InlineData("empty", """{"operation":"replacePassage","passage":" "}""")]
    [InlineData("blank", """{"operation":"addLine","passage":" "}""")]
    [InlineData("junction", """{"operation":"moveJunction","from":[4,3],"to":[1,0]}""")]
    [InlineData("label", """{"operation":"replace","passage":"absent","points":[[1,0],[2,0]]}""")]
    public void Unmatched_corrections_do_not_change_the_input(string scenario, string json)
    {
        var correction = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        correction.Add("description", JsonSerializer.SerializeToElement(scenario));
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(new[] { correction }));
        NetworkLine original = new([new(0, 0), new(0, 1)], "test");
        List<NetworkLine> lines = [original];
        Assert.Throws<InvalidDataException>(() => NetworkCorrections.Apply(lines, document.RootElement));
        Assert.Same(original, Assert.Single(lines));
    }

    [Fact]
    public void Missing_resource_does_not_poison_the_manifest()
    {
        Assert.Throws<InvalidDataException>(() => RoutingData.Open("Passage.Routing.DoesNotExist"));
        using var manifest = RoutingData.Open("Passage.Routing.AssetManifest");
        Assert.True(manifest.Length > 0);
    }

    [Fact]
    public void Non_polygonal_data_is_rejected_by_both_readers()
    {
        var point = new GeometryFactory().CreatePoint(new Coordinate(0, 0));
        Assert.Throws<InvalidDataException>(() => RoutingData.PolygonParts(point).ToArray());
        Assert.Throws<InvalidDataException>(() => new StrictGeography([point]));
        using var document = JsonDocument.Parse("42");
        Assert.Throws<InvalidDataException>(() => RoutingData.ReadLineCoordinates(document.RootElement));
    }

    [Fact]
    public void Interior_markers_cannot_hide_a_sailing_edge()
    {
        GeoPoint start = new(0, 1);
        GeoPoint finish = new(0, 3);
        GeoPoint marker = new(0, 2) { IsPortReference = true };
        Assert.Throws<InvalidOperationException>(() => WaterRouteGeometry.Points([start, marker, finish]));
        Assert.Equal(new[] { start, finish }, WaterRouteGeometry.Points([marker, start, finish, marker]));
    }

    [Fact]
    public void Unknown_terminal_identifier_preserves_the_requested_position()
    {
        var stop = RouteStop.Port(0, 1, "MISSING-TERMINAL");
        Assert.Equal("stop", Assert.Throws<ArgumentException>(() => PortApproachCatalog.ResolvePosition(stop)).ParamName);
        Assert.Equal(new GeoPoint(0, 1), stop.Position);
        Assert.Equal(stop.Position, PortApproachCatalog.ResolvePosition(stop with { PortIdentifier = null }));
    }

    [Fact]
    public void Snap_and_path_search_preserve_cancellation_on_valid_graphs()
    {
        GeoPoint start = new(0, 1);
        GeoPoint end = new(0, 3);
        var network = MaritimeGraphBuilder.Build([new NetworkLine([start, end], null)]);
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.Equal(source.Token, Assert.Throws<OperationCanceledException>(() =>
            NetworkSnapper.Snap(start, network, source.Token)).CancellationToken);
        Assert.Equal(source.Token, Assert.Throws<OperationCanceledException>(() =>
            NetworkSnapper.SnapToSegment(start, network, source.Token)).CancellationToken);
        Assert.Equal(source.Token, Assert.Throws<OperationCanceledException>(() =>
            MaritimePathFinder.Find(network, start, end, source.Token)).CancellationToken);
        Assert.Equal(new[] { start, end }, MaritimePathFinder.Find(network, start, end, default));
    }

    [Fact]
    public void Empty_and_duplicate_river_catalogues_are_not_published()
    {
        PortApproachDefinition first = new([new(1, 2)], [new(1, 2), new(2, 3)], RiverCorridorOrder: 1);
        Assert.Throws<InvalidDataException>(() => CountryApproachLoader.Validate([]));
        Assert.Throws<InvalidDataException>(() => CountryApproachLoader.Validate([first, first]));
        Assert.Equal(first, Assert.Single(CountryApproachLoader.Validate([first])));
    }

    [Fact]
    public void Invalid_exclusion_does_not_replace_the_shared_network()
    {
        using var input = JsonDocument.Parse("""{"excludedPassages":[null],"corrections":[]}""");
        Assert.Throws<InvalidDataException>(() => NetworkCorrections.ReadDefinition(input.RootElement));
        Assert.NotEmpty(NetworkCorrections.ExcludedPassages);
    }

    [Theory]
    [InlineData("[0,0,1]")]
    [InlineData("[1,0,1,1]")]
    [InlineData("[1,2,2,1]")]
    [InlineData("[-181,0,0,1]")]
    [InlineData("[0,-91,1,1]")]
    [InlineData("[0,0,181,1]")]
    [InlineData("[0,0,1,91]")]
    [InlineData("[0,0,1e999,1]")]
    public void Window_bounds_require_finite_ordered_coordinates(string bounds)
    {
        using var source = JsonDocument.Parse($$"""{"bounds":{{bounds}},"resource":"fixture"}""");
        Assert.Throws<InvalidDataException>(() => CoastalData.ReadWindow(source.RootElement));
        using var valid = JsonDocument.Parse("""{"bounds":[-180,-90,180,90],"resource":"fixture"}""");
        Assert.NotNull(CoastalData.ReadWindow(valid.RootElement));
    }

    [Theory]
    [InlineData("-0.0001")]
    [InlineData("0")]
    [InlineData("1e999")]
    public void Buffer_must_be_positive_and_finite(string input)
    {
        using var invalid = JsonDocument.Parse(input);
        using var valid = JsonDocument.Parse("0.0001");
        Assert.Throws<InvalidDataException>(() => CoastalData.ReadPositiveBuffer(invalid.RootElement));
        Assert.Equal(0.0001, CoastalData.ReadPositiveBuffer(valid.RootElement));
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(5, 0, 1)]
    [InlineData(15, 1, 0)]
    [InlineData(25, 1, 8)]
    public void Indexed_land_rejects_unknown_or_truncated_shapes(int shape, int parts, int points)
    {
        var bytes = new byte[48];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, shape);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(36), parts);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), points);
        Assert.Throws<InvalidDataException>(() => GlobalLandReference.ReadPolygon(bytes));
    }

    [Fact]
    public void A_service_resolved_before_host_startup_reports_a_lifecycle_error()
    {
        Assert.Throws<ArgumentNullException>(() => PassageRoutingServiceCollectionExtensions.AddPassageRouting(null!));
        var services = new ServiceCollection();
        services.AddPassageRouting();
        var initial = services.Count;
        services.AddPassageRouting();
        Assert.Equal(initial, services.Count);
        using var provider = new ServiceCollection().AddPassageRouting().BuildServiceProvider();
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IMaritimeRouteService>());
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<MaritimeRouteService>());
    }

    [Fact]
    public void Coastal_path_finder_checks_land_on_either_end_before_searching()
    {
        var finder = new CoastalPathFinder((a, b, _) => a.Longitude > 0 && b.Longitude > 0, (_, _, _) => 1);
        GeoPoint sea = new(0, 1);
        GeoPoint land = new(0, -1);
        foreach (var (a, b) in new[] { (sea, land), (land, sea) })
        {
            var error = Assert.Throws<MaritimeRouteUnavailableException>(() => finder.Find(a, b, default));
            Assert.Equal(MaritimeRouteFailure.EndpointOnLand, error.Reason);
        }
    }

    [Fact]
    public void Coincident_network_vertices_fail_the_graph_engine_without_mutation()
    {
        GeoPoint a = new(0, 1);
        GeoPoint b = new(0, 2);
        var network = MaritimeGraphBuilder.Build([new NetworkLine([a, b], null)]);
        var error = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            MaritimePathFinder.Find(network, a, a, default));
        Assert.Equal(MaritimeRouteFailure.SameNetworkVertex, error.Reason);
        Assert.Equal(new[] { a, b }, MaritimePathFinder.Find(network, a, b, default));
        var first = NetworkSnapper.SnapToSegment(a, network, default);
        var last = NetworkSnapper.SnapToSegment(b, network, default);
        var projected = Assert.Throws<MaritimeRouteUnavailableException>(() =>
            ProjectedRouteFinder.Find(network, first, first, default));
        Assert.Equal(MaritimeRouteFailure.SameNetworkVertex, projected.Reason);
        using var caller = new CancellationTokenSource();
        caller.Cancel();
        Assert.Equal(caller.Token, Assert.Throws<OperationCanceledException>(() =>
            ProjectedRouteFinder.Find(network, first, last, caller.Token)).CancellationToken);
    }

    [Fact]
    public void Null_stops_and_output_only_coordinate_flags_are_rejected_in_the_middle()
    {
        var service = MaritimeRouteService.CreateDefault();
        var stop = RouteStop.Coordinate(-30, -140);
        var end = RouteStop.Coordinate(-30, -139);
        RouteStop[] invalid = [null!, stop with { Position = null! },
            stop with { Position = stop.Position with { IsCoordinateEndpoint = true } },
            stop with { Position = stop.Position with { IsPortReference = true } }];
        foreach (var middle in invalid)
        {
            Assert.Equal("stops", Assert.Throws<ArgumentException>(() =>
                service.CalculateRoute([stop, middle, end])).ParamName);
        }
        Assert.True(service.CalculateRoute([stop, end]).DistanceNauticalMiles > 0);
    }
}
