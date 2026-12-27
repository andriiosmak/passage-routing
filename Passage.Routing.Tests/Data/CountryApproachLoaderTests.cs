using System.Text.Json;
using Passage.Routing.Approaches;
using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

// Exercises the common approach schema independently of any specific country or port.
[Xunit.Trait("Category", "Data")]
public sealed class CountryApproachLoaderTests
{
    [Xunit.Trait("Suite", "Data")]
    [Fact]
    public void Loads_a_terminal_branch_at_the_declared_waterway_vertex()
    {
        using var document = JsonDocument.Parse(
            """
            {
              "waterways": [{"id":"river","guide":[[1,2],[2,2],[3,2]]}],
              "ports": [
                {"name":"Branch","aliases":[[2,3]],"waterway":"river","waterwayStart":1,"branch":[[2,3],[2,2]]}
              ]
            }
            """
        );
        var definition = Assert.Single(CountryApproachLoader.ReadCountry(document.RootElement));
        Assert.Equal(new GeoPoint[] { new(3, 2), new(2, 2), new(2, 3) }, definition.Guide);
    }

    [Xunit.Trait("Suite", "Data")]
    [Fact]
    public void Every_guide_anchor_resolves_to_the_same_approach_as_its_directory_alias()
    {
        foreach (var definition in CountryApproachLoader.Load().Where(definition => definition.Guide is not null))
        {
            var anchor = definition.Guide![0];
            var legacy = definition.Aliases[0];
            Assert.Equal(PortApproachCatalog.HarbourApproach(legacy), PortApproachCatalog.HarbourApproach(anchor));
            Assert.Equal(PortApproachCatalog.NetworkApproach(legacy), PortApproachCatalog.NetworkApproach(anchor));
        }
    }

    [Xunit.Trait("Suite", "Data")]
    [Fact]
    public void Authoritative_fairway_provenance_is_bound_to_the_saved_guide()
    {
        var definitions = CountryApproachLoader.Load().Where(item => item.VerifiedFairwaySource is not null).ToArray();
        var riga = Assert.Single(definitions, item => item.VerifiedFairwaySource!.Contains("rop.lv", StringComparison.OrdinalIgnoreCase));
        var saigon = Assert.Single(definitions, item => item.Guide!.Contains(new GeoPoint(10.7662757, 106.7101453)));
        var phuMy = Assert.Single(definitions, item => item.Guide!.Contains(new GeoPoint(10.5807243, 107.02362865)));

        Assert.Equal(13, riga.Guide!.Count);
        Assert.Contains(new GeoPoint(57.10855, 23.94975), riga.Guide);
        Assert.Contains(new GeoPoint(56.9583, 24.0916), riga.Guide);
        Assert.Contains("vpa.org.vn", saigon.VerifiedFairwaySource, StringComparison.Ordinal);
        Assert.Contains(new GeoPoint(10.766667, 106.716667), saigon.Aliases);
        Assert.Contains("vpa.org.vn", phuMy.VerifiedFairwaySource, StringComparison.Ordinal);
    }

    [Xunit.Trait("Suite", "Data")]
    [Fact]
    public void Loads_shared_waterways_and_optional_waypoints_using_the_same_schema()
    {
        using var document = JsonDocument.Parse(
            """
            {
              "waterways": [{"id":"river","guide":[[1,2],[2,2],[3,2]]}],
              "ports": [
                {"name":"Upstream","aliases":[[1,2]],"waterway":"river","identifier":"UP","riverCorridorOrder":1},
                {"name":"Downstream","aliases":[[2,2]],"waterway":"river","waterwayStart":1,"gateway":[3,2]},
                {"name":"Offshore","aliases":[[4,2]],"additionalWaypoint":[4.5,2]}
              ]
            }
            """
        );
        var definitions = CountryApproachLoader.ReadCountry(document.RootElement).ToArray();

        Assert.Equal(3, definitions.Length);
        Assert.Same(definitions[0].Waterway, definitions[1].Waterway);
        Assert.Equal(new GeoPoint[] { new(2, 1), new(2, 2), new(2, 3) }, definitions[0].Guide);
        Assert.Equal(new GeoPoint[] { new(2, 2), new(2, 3) }, definitions[1].Guide);
        Assert.Equal(new GeoPoint(2, 3), definitions[1].Gateway);
        Assert.Null(definitions[2].Guide);
        Assert.Equal(new GeoPoint(2, 4.5), definitions[2].AdditionalWaypoint);
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Theory]
    [InlineData("case-01", """{"name":"Port","aliases":[[1,2]],"waterway":"river","waterwayEnd":3}""")]
    [InlineData("case-02", """{"name":"Port","aliases":[[1,2]],"waterway":"river","waterwayStart":1,"waterwayEnd":1}""")]
    [InlineData("case-03", """{"name":"Port","aliases":[[1,2]],"guide":[[1,2],[2,2]],"waterwayEnd":1}""")]
    [InlineData("case-04", "{\"name\":\"Port\",\"aliases\":[],\"guide\":[[1,2],[2,2]]}")]
    [InlineData("case-05", "{\"name\":\"Port\",\"aliases\":[[181,2]],\"guide\":[[1,2],[2,2]]}")]
    [InlineData("case-06", "{\"name\":\"Port\",\"aliases\":[[1,2]],\"guide\":[[1,2]]}")]
    [InlineData("case-07", "{\"name\":\"Port\",\"aliases\":[[1,2]],\"waterway\":\"missing\"}")]
    [InlineData("case-08", "{\"name\":\"Port\",\"aliases\":[[1,2]],\"waterway\":\"river\",\"waterwayStart\":2}")]
    [InlineData("case-09", "{\"name\":\"Port\",\"aliases\":[[1,2]]}")]
    [InlineData("case-10", "{\"name\":\"Port\",\"aliases\":[[1,2]],\"waterway\":\"river\",\"waterwayStart\":1,\"branch\":[[1,3],[3,2]]}")]
    [InlineData("case-11", "{\"name\":\"Port\",\"aliases\":[[1,2]],\"guide\":[[1,2],[2,2]],\"branch\":[[1,3],[2,2]]}")]
    [InlineData("case-12", "{\"name\":\"Port\",\"aliases\":[[1,2]],\"verifiedFairwaySource\":\"https://example.org/fairway\"}")]
    [InlineData("case-13", "{\"name\":\"Port\",\"aliases\":[[1,2]],\"guide\":[[1,2],[2,2]],\"verifiedFairwaySource\":\"file:///tmp/route\"}")]
    [InlineData("case-14", """{"name":"Port","aliases":[[1,2]],"additionalWaypoint":[2,2],"outerGuide":[[1,2],[2,2]]}""")]
    [InlineData("case-15", """{"name":" ","aliases":[[1,2]],"guide":[[1,2],[2,2]]}""")]
    [InlineData("case-16", """{"name":"Port","aliases":[[1,2]],"guide":[[1,2],[2,2]],"identifier":" "}""")]
    public void Rejects_invalid_country_approach_definitions(string scenario, string port)
    {
        Assert.NotEmpty(scenario);
        using var document = JsonDocument.Parse(
            $$"""
            {"waterways":[{"id":"river","guide":[[1,2],[2,2],[3,2]]}],"ports":[{{port}}]}
            """
        );

        Assert.Throws<InvalidDataException>(() => CountryApproachLoader.ReadCountry(document.RootElement).ToArray());
    }
}
