using System.Text.Json;
using Passage.Routing.Algorithms;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Checks reusable graph repairs against a synthetic network without geographic exceptions.
[Xunit.Trait("Category", "Unit")]
public sealed class NetworkCorrectionTests
{
    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public void Applies_ordered_segment_replacement_junction_movement_and_passage_replacement()
    {
        List<NetworkLine> lines =
        [
            new([new(0, 0), new(0, 1), new(0, 2), new(0, 3)], null),
            new([new(0, 2), new(1, 2)], null),
            new([new(0, 3), new(1, 3)], "canal"),
            new([new(1, 2), new(1, 3)], null)
        ];
        using var document = JsonDocument.Parse(
            """
            [
              {"operation":"replace","before":[[1,0],[2,0]],"points":[[1,0],[1.5,0.25],[2,0]]},
              {"operation":"moveJunction","from":[2,0],"to":[2,0.5]},
              {"operation":"removeLine","before":[[2,1],[3,1]]},
              {"operation":"replacePassage","passage":"canal","points":[[3,0],[3.25,0.5],[3,1]]},
              {"operation":"addLine","points":[[3,1],[4,1]]}
            ]
            """
        );

        NetworkCorrections.Apply(lines, document.RootElement);

        Assert.Equal(4, lines.Count);
        Assert.Equal(new GeoPoint[] { new(0, 0), new(0, 1), new(0.25, 1.5), new(0.5, 2), new(0, 3) }, lines[0].Points);
        Assert.Equal(new GeoPoint[] { new(0.5, 2), new(1, 2) }, lines[1].Points);
        Assert.Equal("canal", lines[2].Passage);
        Assert.Equal(new GeoPoint[] { new(0, 3), new(0.5, 3.25), new(1, 3) }, lines[2].Points);
        Assert.Equal(new GeoPoint[] { new(1, 3), new(1, 4) }, lines[3].Points);
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public void Graph_builder_excludes_data_selected_passages_without_removing_source_lines()
    {
        var start = new GeoPoint(0, 0);
        var end = new GeoPoint(0, 1);
        List<NetworkLine> lines =
        [
            new([start, end], "restricted"),
            new([start, new(1, 0)], null),
            new([end, new(1, 1)], "permitted")
        ];

        var network = MaritimeGraphBuilder.Build(lines, excludedPassages: new HashSet<string> { "restricted" });

        Assert.Equal(3, network.Lines.Count);
        Assert.DoesNotContain(network.Neighbors(network.GetNode(start)), edge => edge.Key == network.GetNode(end));
        Assert.Contains(network.Neighbors(network.GetNode(end)), edge => edge.Key == network.GetNode(new(1, 1)));
    }

    [Xunit.Trait("Suite", "Unit")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Snapping_and_projection_use_only_eligible_passages(bool reverse)
    {
        var start = new GeoPoint(1, 0);
        var end = new GeoPoint(1, 2);
        NetworkLine[] lines = [new([new(0, 0), new(0, 2)], "restricted"), new([start, end], null)];
        var network = MaritimeGraphBuilder.Build(lines, excludedPassages: new HashSet<string> { "restricted" });
        var a = new GeoPoint(0, 0.1);
        var b = new GeoPoint(0, 0.2);
        if (reverse)
        {
            (a, b) = (b, a);
        }

        Assert.Equal(start, NetworkSnapper.Snap(a, network, default));
        Assert.Equal(start, NetworkSnapper.Snap(b, network, default));
        var origin = NetworkSnapper.SnapToSegment(a, network, default);
        var destination = NetworkSnapper.SnapToSegment(b, network, default);
        Assert.Equal(start, origin.Start);
        Assert.Equal(end, destination.End);
        Assert.Equal(new[] { origin.Point, destination.Point }, ProjectedRouteFinder.Find(network, origin, destination, default));
        Assert.Equal(2, network.Lines.Count);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public void All_excluded_lines_cannot_be_snapped()
    {
        NetworkLine[] lines = [new([new(0, 0), new(0, 2)], "restricted")];
        var network = MaritimeGraphBuilder.Build(lines, excludedPassages: new HashSet<string> { "restricted" });
        var point = new GeoPoint(0, 1);

        Assert.Equal(MaritimeRouteFailure.CannotSnap, Assert.Throws<MaritimeRouteUnavailableException>(() => NetworkSnapper.Snap(point, network, default)).Reason);
        Assert.Equal(MaritimeRouteFailure.CannotSnap, Assert.Throws<MaritimeRouteUnavailableException>(() => NetworkSnapper.SnapToSegment(point, network, default)).Reason);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Theory]
    [InlineData("[[1,0],[3,0]]", "[[1,0],[3,0]]")]
    [InlineData("[[1,0],[2,0]]", "[[1,0],[3,0]]")]
    public void Rejects_missing_targets_and_replacements_that_break_junctions(string before, string points)
    {
        List<NetworkLine> lines = [new([new(0, 1), new(0, 2)], null)];
        using var document = JsonDocument.Parse(
            $$"""
            [{"description":"synthetic correction","operation":"replace","before":{{before}},"points":{{points}}}]
            """
        );

        Assert.Throws<InvalidDataException>(() => NetworkCorrections.Apply(lines, document.RootElement));
        Assert.Equal(new GeoPoint[] { new(0, 1), new(0, 2) }, Assert.Single(lines).Points);
    }
}
