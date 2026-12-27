using NetTopologySuite.IO;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

// Checks the strict model independently of routing convenience masks.
[Xunit.Trait("Category", "Unit")]
public sealed class StrictGeographyTests
{
    [Xunit.Trait("Suite", "Unit")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Clearance_checks_the_entire_segment_and_wrapped_shorelines(bool dateline)
    {
        var coast = dateline
            ? "POLYGON ((-179.9999 0.039, -179.9998 0.039, -179.9998 0.041, -179.9999 0.041, -179.9999 0.039))"
            : "POLYGON ((0.039 0.0001, 0.041 0.0001, 0.041 0.0002, 0.039 0.0002, 0.039 0.0001))";
        var model = new StrictGeography([new WKTReader().Read(coast)]);
        var start = dateline ? new GeoPoint(0, 179.99995) : new GeoPoint(0, 0);
        var end = dateline ? new GeoPoint(0.08, 179.99995) : new GeoPoint(0, 0.08);

        Assert.False(model.CanTravel(start, end));
        Assert.False(model.CanTravel(end, start));
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public void Equivalent_dateline_and_unwrapped_positions_are_valid_water()
    {
        var model = new StrictGeography([]);
        var coast = new Coastline([]);
        Assert.Equal(GeographicPlacement.Water, model.ClassifyExact(new(0, 181)));
        Assert.True(coast.CanTravel(new(0, 180), new(1, -180)));
        Assert.True(coast.CanTravel(new(1, -180), new(0, 180)));
        Assert.True(model.CanTravel(new(0, 180), new(1, -180)));
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public void Opposite_bank_changes_clearance_even_when_both_banks_are_one_polygon()
    {
        var reader = new WKTReader();
        var narrow = new StrictGeography([reader.Read("POLYGON ((-0.01 -0.03, 0.01 -0.03, 0.01 0.03, -0.01 0.03, -0.01 -0.03), (-0.0005 -0.02, -0.0005 0.02, 0.001 0.02, 0.001 -0.02, -0.0005 -0.02))")]);
        var wide = new StrictGeography([reader.Read("POLYGON ((-0.01 -0.03, 0.01 -0.03, 0.01 0.03, -0.01 0.03, -0.01 -0.03), (-0.0005 -0.02, -0.0005 0.02, 0.003 0.02, 0.003 -0.02, -0.0005 -0.02))")]);

        Assert.True(narrow.CanTravel(new(-0.01, 0), new(0.01, 0)));
        Assert.False(wide.CanTravel(new(-0.01, 0), new(0.01, 0)));
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public void Land_island_boundary_and_open_water_are_distinct()
    {
        var model = new StrictGeography(
            [new WKTReader().Read("POLYGON ((0 0, 2 0, 2 2, 0 2, 0 0), (0.5 0.5, 1.5 0.5, 1.5 1.5, 0.5 1.5, 0.5 0.5))"),
            new WKTReader().Read("POLYGON ((0.9 0.9, 1.1 0.9, 1.1 1.1, 0.9 1.1, 0.9 0.9))")]
        );
        Assert.Equal(GeographicPlacement.Land, model.Classify(new(0.25, 0.25)));
        Assert.Equal(GeographicPlacement.Land, model.Classify(new(1, 1)));
        Assert.Equal(GeographicPlacement.Uncertain, model.Classify(new(0, 1)));
        Assert.Equal(GeographicPlacement.Uncertain, model.Classify(new(-0.001, 1)));
        Assert.Equal(GeographicPlacement.Water, model.ClassifyExact(new(-0.001, 1)));
        Assert.Equal(GeographicPlacement.Water, model.Classify(new(1.3, 1.3)));
        Assert.False(model.CanTravel(new(-1, 1), new(3, 1)));
        Assert.True(model.CanTravel(new(1, -0.02), new(1, -0.001)));
        Assert.True(model.CanTravel(new(-1, 179), new(-1, -179)));
        Assert.Equal(GeographicPlacement.Uncertain, model.Classify(new(85, 0)));
    }

    [Xunit.Trait("Suite", "Unit")]
    [Fact]
    public void Narrow_channel_clearance_uses_measured_bank_width_without_accepting_bank_hugging()
    {
        var model = new StrictGeography(
            [new WKTReader().Read("POLYGON ((-0.01 -1, -0.0005 -1, -0.0005 1, -0.01 1, -0.01 -1))"),
             new WKTReader().Read("POLYGON ((0.0005 -1, 0.01 -1, 0.01 1, 0.0005 1, 0.0005 -1))")]
        );
        var centerlineStart = new GeoPoint(-0.5, 0);
        var centerlineEnd = new GeoPoint(0.5, 0);
        Assert.Equal(GeographicPlacement.Water, model.ClassifyExact(centerlineStart));
        Assert.True(model.CanTravel(centerlineStart, centerlineEnd));
        Assert.True(model.CanTravel(new(-0.5, -0.0002), new(0.5, -0.0002)));
        Assert.False(model.CanTravel(new(-0.5, -0.00032), new(0.5, -0.00032)));
        Assert.Equal(GeographicPlacement.Land, model.Classify(new(-0.005, -0.005)));
    }
}
