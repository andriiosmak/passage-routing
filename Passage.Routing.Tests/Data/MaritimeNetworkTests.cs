using GeoPoint = Passage.Routing.Contracts.GeoPoint;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Passage.Routing.Algorithms;
using Passage.Routing.Network;
using Xunit;
using Xunit.Abstractions;

namespace Passage.Routing.Tests;

// Guards bundled network integrity, snapping semantics and deployment-independent loading.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Data")]
public sealed class MaritimeNetworkTests(ITestOutputHelper output)
{
    [Xunit.Trait("Suite", "Data")]
    [Fact]
    public async Task Embedded_network_matches_reference_fingerprint_and_routes_without_filesystem_data()
    {
        using var stream = typeof(MaritimeNetwork).Assembly.GetManifestResourceStream("Passage.Routing.MaritimeNetwork");
        Assert.NotNull(stream);
        var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        Assert.Equal("dd04384571e626fc4f33c071a4544a1160406f3b8014c921ef112220d7ed1cec", hash);
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        var network = MaritimeNetworkLoader.LoadDefault();
        output.WriteLine(
            $"Network load: {watch.Elapsed.TotalMilliseconds:F1} ms; allocations: {GC.GetAllocatedBytesForCurrentThread() - allocated:N0} bytes."
        );
        // The loader substitutes charted canal and harbour connections and removes the Møn chord.
        // The Montréal Seaway replacement contributes 77 points in place of the original three.
        // The Sulina repair removes three obsolete lines and adds two lines with 13 net points.
        // The New Zealand corrections add 15 lines with 67 points and seven points to the Fiordland replacement.
        // The Australian harbour repairs add eight lines with 124 points.
        // Five surveyed inland channel axes are independent graph components.
        // The Japan connections replace one coarse line with eleven lines and refine Kanmon Strait (+84 points).
        // Seven Korean connections add 47 points around the southern and western coasts.
        // North American inland links add 14 lines and 393 net vertices.
        // Mauritius–Réunion and the east coast of Taiwan add one link each.
        // Relocating the two Pohnpei junctions preserves the line and point counts.
        // Remove the Menai Strait shortcut through Anglesey.
        // The Lake Superior offshore connection joins the Keweenaw approach to the trunk.
        // Two obsolete island crossings give way to three open-water connections.
        // The reviewed channel and offshore revisions remove one net line and add 40 vertices.
        Assert.Equal(72538, network.Lines.Count);
        // The Cape Cod Canal, St Lawrence and New York connections add 67 points.
        // The Jiuduansha tidal-flat correction adds five points to the Yangtze edge.
        // The mapped Panama Canal alignment adds 30 vertices while retaining both junctions.
        // Updated canal and harbour approaches add 86 vertices.
        // Two additional lock-alignment vertices and 598 mapped river and canal points.
        // The Mauritius link adds three vertices and the Taiwan link adds eight.
        // The removed shortcut had three points including its two shared junctions.
        // Great Lakes and St Lawrence junction and channel revisions add 60 net points.
        // Offshore connections and the Corinth Canal alignment add 23 net points.
        // The outer Oslofjord alignment replaces two inland turns with seven channel points.
        // An offshore turn keeps the Tuamotu trunk north of the atolls.
        Assert.Equal(153155, network.Lines.Sum(line => line.Points.Count));
        Assert.True(network.Coordinates.Count > 30_000);
        Assert.Contains(network.Coordinates, p => p.Longitude > 180);
        Assert.Contains(network.Lines, line => line.Passage == "northwest");
        var router = new MaritimeRouteService(network);
        var crossing = await router.GetRouteAsync([new(44.406667, 8.861389), new(37.933333, 23.65)], default);
        Assert.True(crossing.DistanceNauticalMiles is > 0);
        Assert.True(crossing.Points.Count >= 2);
    }

    [Xunit.Trait("Suite", "Data")]
    [Fact]
    public void Dateline_node_identity_joins_both_longitude_spellings()
    {
        Assert.Equal(MaritimeNetwork.Identity(new(0, 180)), MaritimeNetwork.Identity(new(0, -180)));
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Theory]
    [InlineData("case-01", "{\"type\":\"Point\",\"features\":[]}")]
    [InlineData("case-02", "{\"type\":\"FeatureCollection\",\"features\":[]}")]
    [InlineData("case-03", "{\"type\":\"FeatureCollection\",\"features\":[{\"geometry\":{\"type\":\"Point\",\"coordinates\":[1,2]}}]}")]
    [InlineData("case-04", "{\"type\":\"FeatureCollection\",\"features\":[{\"geometry\":{\"type\":\"LineString\",\"coordinates\":[[1,2]]}}]}")]
    [InlineData("case-05", "{\"type\":\"FeatureCollection\",\"features\":[{\"geometry\":{\"type\":\"LineString\",\"coordinates\":[[1,91],[2,2]]}}]}")]
    [InlineData("case-06", "{\"type\":\"FeatureCollection\",\"features\":[{\"geometry\":{\"type\":\"LineString\",\"coordinates\":[[1,2,3],[2,2]]}}]}")]
    public void Invalid_networks_fail_loudly(string scenario, string json)
    {
        Assert.NotEmpty(scenario);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        Assert.Throws<InvalidDataException>(() => MaritimeNetworkLoader.Load(stream));
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Theory]
    [InlineData("[[181,0],[182,1]]")]
    [InlineData("[[1,0,3],[2,1]]")]
    [InlineData("[[1,0]]")]
    [InlineData("""[["longitude",0],[2,1]]""")]
    public void Regional_line_reader_rejects_invalid_coordinates(string json)
    {
        using var document = JsonDocument.Parse(json);
        Assert.Throws<InvalidDataException>(() => RoutingData.ReadLineCoordinates(document.RootElement));
    }

    [Xunit.Trait("Suite", "Data")]
    [Fact]
    public void Network_line_reader_preserves_unwrapped_longitudes()
    {
        using var document = JsonDocument.Parse("[[180.755,1],[181,2]]");
        var points = RoutingData.ReadLineCoordinates(document.RootElement, allowUnwrappedLongitude: true);
        Assert.Equal(new GeoPoint(1, 180.755), points[0]);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void Snapping_uses_nearest_line_then_vertex_not_nearest_global_vertex()
    {
        using var stream = new MemoryStream(
            Encoding.UTF8.GetBytes(
                """
            {"type":"FeatureCollection","features":[
                {"geometry":{"type":"LineString","coordinates":[[-10,0],[10,0]]}},
                {"geometry":{"type":"LineString","coordinates":[[0,0.5],[0,1]]}}]}
            """
            )
        );
        var network = MaritimeNetworkLoader.Load(stream);
        Assert.Equal(new GeoPoint(0, -10), NetworkSnapper.Snap(new(0.1, 0), network, default));
        Assert.ThrowsAny<OperationCanceledException>(
            () => NetworkSnapper.Snap(new(0.1, 0), network, new CancellationToken(true))
        );
    }

    [Xunit.Trait("Suite", "Data")]
    [Theory]
    [InlineData(-0.000005, 0)]
    [InlineData(0.000005, 1)]
    [InlineData(-0.000006, -1)]
    public void Node_identity_matches_javascript_rounding(double longitude, long expected)
    {
        Assert.Equal(expected, MaritimeNetwork.Identity(new(0, longitude)).Item1);
    }
}
