using NetTopologySuite.Geometries;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Xunit;

namespace Passage.Routing.Tests;

// Exercises the offshore preference and its preservation of constrained route geometry.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class OpenSeaClearanceTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void Open_water_routes_keep_ten_nautical_miles_from_land_where_space_exists(double extent)
    {
        var factory = new GeometryFactory();
        var island = factory.ToGeometry(new Envelope(-0.12, 0.12, 0.06, 0.2));
        var coastline = new Coastline([island]);
        var geography = new StrictGeography([island]);
        GeoPoint[] route = [new(0, -extent), new(0, extent)];
        var protectedPoints = route.ToHashSet();
        var protectedLinks = new HashSet<(GeoPoint, GeoPoint)>();
        var refiner = new OpenSeaClearanceRefiner(coastline, geography);

        Assert.False(geography.HasOffshoreClearance(route[0], route[1], default));
        var refined = refiner.Refine(route, protectedPoints, protectedLinks, default);
        Assert.Equal(route[0], refined[0]);
        Assert.Equal(route[^1], refined[^1]);
        Assert.True(refined.Count > 2);
        Assert.All(
            refined.Zip(refined.Skip(1)),
            edge =>
            {
                Assert.True(geography.HasOffshoreClearance(edge.First, edge.Second, default));
                Assert.True(coastline.CanTravel(edge.First, edge.Second));
                Assert.NotEqual(edge.First, edge.Second);
            }
        );
        var reversed = refiner.Refine(route.Reverse().ToArray(), protectedPoints, protectedLinks, default);
        Assert.Equal(refined, reversed.Reverse());
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Nearby_ports_on_an_open_coast_can_still_use_offshore_water()
    {
        var factory = new GeometryFactory();
        var land = factory.ToGeometry(new Envelope(-2, 2, -1, 0));
        var coastline = new Coastline([land]);
        var geography = new StrictGeography([land]);
        GeoPoint[] route = [new(0.05, -0.2), new(0.05, 0.2)];
        var refiner = new OpenSeaClearanceRefiner(coastline, geography);

        var refined = refiner.Refine(route, route.ToHashSet(), new HashSet<(GeoPoint, GeoPoint)>(), default);

        Assert.Equal(route[0], refined[0]);
        Assert.Equal(route[^1], refined[^1]);
        Assert.Contains(refined.Zip(refined.Skip(1)), edge => geography.HasOffshoreClearance(edge.First, edge.Second, default));
        Assert.All(refined.Zip(refined.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
        Assert.Equal(refined, refiner.Refine(route.Reverse().ToArray(), route.ToHashSet(), new HashSet<(GeoPoint, GeoPoint)>(), default).Reverse());
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Longer_coastal_route_with_no_clear_vertices_finds_a_continuous_offshore_leg()
    {
        var factory = new GeometryFactory();
        var land = factory.ToGeometry(new Envelope(-2, 2, -1, 0));
        var coastline = new Coastline([land]);
        var geography = new StrictGeography([land]);
        GeoPoint[] route = [new(0.05, -1), new(0.05, 0), new(0.05, 1)];
        var refiner = new OpenSeaClearanceRefiner(coastline, geography);

        var refined = refiner.Refine(route, new HashSet<GeoPoint> { route[0], route[^1] }, new HashSet<(GeoPoint, GeoPoint)>(), default);

        Assert.Equal(route[0], refined[0]);
        Assert.Equal(route[^1], refined[^1]);
        Assert.All(refined.Zip(refined.Skip(1)), edge => Assert.True(coastline.CanTravel(edge.First, edge.Second)));
        var clearLength = refined.Zip(refined.Skip(1)).Where(edge => geography.HasOffshoreClearance(edge.First, edge.Second, default))
            .Sum(edge => GeographicDistance.Kilometers(edge.First, edge.Second));
        Assert.True(clearLength > 100, $"Only {clearLength:F1} km clear of coastal land.");
        Assert.Equal(refined, refiner.Refine(route.Reverse().ToArray(), new HashSet<GeoPoint> { route[0], route[^1] }, new HashSet<(GeoPoint, GeoPoint)>(), default).Reverse());
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Independent_reference_can_reject_insufficient_clearance_even_if_the_runtime_land_mask_is_empty()
    {
        var factory = new GeometryFactory();
        var land = factory.ToGeometry(new Envelope(-0.12, 0.12, 0.06, 0.2));
        var coastline = new Coastline([], shortcutValidationRegions: [(new Envelope(-2, 2, -1, 1), land)]);
        Assert.True(coastline.CanUseExtendedShortcut(new(0, -1), new(0, 1)));
        Assert.False(coastline.HasReferenceClearance(new(0, -1), new(0, 1), 18.52));
        Assert.True(coastline.HasReferenceClearance(new(-0.3, -1), new(-0.3, 1), 18.52));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(0.12, 0.12)]
    [InlineData(0.23, 0.07)]
    public void Narrow_straits_keep_the_existing_valid_route_when_ten_miles_is_impossible(double north, double south)
    {
        var factory = new GeometryFactory();
        Geometry[] banks = [factory.ToGeometry(new Envelope(-2, 2, north, 1)), factory.ToGeometry(new Envelope(-2, 2, -1, -south))];
        var coastline = new Coastline(banks);
        var geography = new StrictGeography(banks);
        GeoPoint[] route = [new(0, -1), new(0, 0), new(0, 1)];
        var refiner = new OpenSeaClearanceRefiner(coastline, geography);
        Assert.True(geography.IsNarrowPassage(route[0], route[1], default));
        Assert.True(coastline.CanTravel(route[0], route[1]));
        Assert.Equal(route, refiner.Refine(route, new HashSet<GeoPoint> { route[0], route[^1] }, new HashSet<(GeoPoint, GeoPoint)>(), default));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Protected_harbour_and_passage_links_are_never_replaced()
    {
        var factory = new GeometryFactory();
        var island = factory.ToGeometry(new Envelope(-0.12, 0.12, 0.06, 0.2));
        var coastline = new Coastline([island]);
        var geography = new StrictGeography([island]);
        GeoPoint[] route = [new(0, -1), new(0, 1)];
        var refiner = new OpenSeaClearanceRefiner(coastline, geography);
        var protectedLinks = new HashSet<(GeoPoint, GeoPoint)> { (route[0], route[1]) };
        Assert.Equal(route, refiner.Refine(route, route.ToHashSet(), protectedLinks, default));
        Assert.Equal(route.Reverse(), refiner.Refine(route.Reverse().ToArray(), route.ToHashSet(), protectedLinks, default));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public void Clearance_is_measured_across_the_dateline_and_in_nautical_miles()
    {
        var factory = new GeometryFactory();
        var island = factory.ToGeometry(new Envelope(-179.99, -179.85, 0.1, 0.2));
        var geography = new StrictGeography([island]);
        Assert.False(geography.HasOffshoreClearance(new(0, 179.5), new(0, -179.5), default));
        Assert.True(geography.HasOffshoreClearance(new(-0.3, 179.5), new(-0.3, -179.5), default));
        Assert.Equal(18.52, StrictGeography.PreferredOffshoreClearanceKilometers, 8);
    }
}
