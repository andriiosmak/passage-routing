using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Checks the restored Australian harbour graph connections and legacy harbour markers.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class AustralianPortApproachTests
{
    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(-33.933333, 137.616667, -33.9205, 137.625, -35.5625, 136.62525, false)]
    [InlineData(-33.933333, 137.616667, -33.9205, 137.625, -35.5625, 136.62525, true)]
    [InlineData(-33.183333, 138.016667, -33.1756372, 138.0124807, -35.5625, 136.62525, false)]
    [InlineData(-33.183333, 138.016667, -33.1756372, 138.0124807, -35.5625, 136.62525, true)]
    [InlineData(-24.866667, 152.35, -24.7709895, 152.3804769, -24.8, 153.4, false)]
    [InlineData(-24.866667, 152.35, -24.7709895, 152.3804769, -24.8, 153.4, true)]
    [InlineData(-41.45, 147.116667, -41.4349337, 147.1278769, -39.5125, 146.848, false)]
    [InlineData(-41.45, 147.116667, -41.4349337, 147.1278769, -39.5125, 146.848, true)]
    [InlineData(-34.433333, 137.916667, -34.4393183, 137.9265983, -35.7, 138.0, false)]
    [InlineData(-34.433333, 137.916667, -34.4393183, 137.9265983, -35.7, 138.0, true)]
    public async Task Legacy_port_reaches_the_corrected_berth_and_offshore_exit(
        double latitude,
        double longitude,
        double anchorLatitude,
        double anchorLongitude,
        double offshoreLatitude,
        double offshoreLongitude,
        bool inbound
    ) {
        var network = MaritimeNetworkLoader.LoadDefault();
        var port = new GeoPoint(latitude, longitude);
        var offshore = new GeoPoint(offshoreLatitude, offshoreLongitude);
        var route = await new MaritimeRouteService(network).GetRouteAsync(
            inbound ? [offshore, port] : [port, offshore],
            default
        );
        var water = WaterRouteGeometry.Points(route.Points);
        var berth = inbound ? water[^1] : water[0];
        Assert.Equal(new GeoPoint(anchorLatitude, anchorLongitude), berth);
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(network.Coastline!.CanTravel(edge.First, edge.Second)));
        Assert.Contains(water, point => GeographicDistance.Kilometers(point, offshore) < 1);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Bundaberg_to_Gladstone_does_not_detour_around_Kgari(bool inbound)
    {
        var bundaberg = new GeoPoint(-24.7709895, 152.3804769);
        var gladstone = new GeoPoint(-23.85, 151.25);
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(
            inbound ? [gladstone, bundaberg] : [bundaberg, gladstone],
            default
        );
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(bundaberg, inbound ? water[^1] : water[0]);
        Assert.InRange(route.DistanceNauticalMiles!.Value, 60, 125);
        Assert.All(water, point => Assert.True(point.Longitude < 152.9));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Bundaberg_exact_offshore_coordinate_does_not_double_back_upriver(bool inbound)
    {
        var bundaberg = new GeoPoint(-24.7709895, 152.3804769);
        var offshore = new GeoPoint(-24.8, 153.4) { IsCoordinateEndpoint = true };
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(
            inbound ? [offshore, bundaberg] : [bundaberg, offshore],
            default
        );
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(bundaberg, inbound ? water[^1] : water[0]);
        var riverPoints = water.Where(point => point.Longitude < 152.401);
        Assert.All(riverPoints, point => Assert.True(point.Latitude >= bundaberg.Latitude));
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(StrictGeography.Shared.CanTravel(edge.First, edge.Second)));
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tamar_exact_offshore_route_does_not_double_back_at_the_river_bend(bool inbound)
    {
        var launceston = new GeoPoint(-41.4349337, 147.1278769);
        var offshore = new GeoPoint(-39.5125, 146.848) { IsCoordinateEndpoint = true };
        var bendStart = new GeoPoint(-41.1832016, 146.9250269);
        var bendEnd = new GeoPoint(-41.1793085, 146.9332179);
        Assert.True(StrictGeography.Shared.CanTravel(bendStart, bendEnd));
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(
            inbound ? [offshore, launceston] : [launceston, offshore],
            default
        );
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(launceston, inbound ? water[^1] : water[0]);
        Assert.Contains(
            water.Zip(water.Skip(1)),
            edge => edge.First == (inbound ? bendEnd : bendStart) && edge.Second == (inbound ? bendStart : bendEnd)
        );
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Wallaroo_and_Ardrossan_use_the_direct_investigator_strait_connection(bool inbound)
    {
        var wallaroo = new GeoPoint(-33.9205, 137.625);
        var ardrossan = new GeoPoint(-34.4393183, 137.9265983);
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(
            inbound ? [ardrossan, wallaroo] : [wallaroo, ardrossan],
            default
        );
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(inbound ? ardrossan : wallaroo, water[0]);
        Assert.Equal(inbound ? wallaroo : ardrossan, water[^1]);
        Assert.DoesNotContain(water, point => point.Latitude < -35.65);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Launceston_eastern_coordinate_uses_Banks_Strait_without_a_northern_detour(bool inbound)
    {
        var launceston = new GeoPoint(-41.4349337, 147.1278769);
        var offshore = new GeoPoint(-40.8525, 149.44575) { IsCoordinateEndpoint = true };
        var route = await MaritimeRouteService.CreateDefault().GetRouteAsync(
            inbound ? [offshore, launceston] : [launceston, offshore],
            default
        );
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.Equal(launceston, inbound ? water[^1] : water[0]);
        Assert.InRange(route.DistanceNauticalMiles!.Value, 130, 190);
        Assert.All(water, point => Assert.True(point.Latitude < -40.5));
        Assert.All(water.Zip(water.Skip(1)), edge => Assert.True(StrictGeography.Shared.CanTravel(edge.First, edge.Second)));
    }
}
