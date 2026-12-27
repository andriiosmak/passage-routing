using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

// Replays directory markers that previously snapped away from water or produced a shoreline warning.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class ReviewedPortPinTests
{
    private static readonly Lazy<MaritimeRouteService> Router = new(() => MaritimeRouteService.CreateIndexedDefault());

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("HKHKG", 22.286364, 114.18831, 22.28495503284836, 114.23846558969541)]
    [InlineData("ARBUE", -34.593, -58.361, -34.5575862212749, -58.314265933349986)]
    [InlineData("ARUSH", -54.8171661, -68.2987037, -54.82522677035056, -68.23924761878455)]
    [InlineData("BLGUS", 17.901701, -62.854705, 17.88010200784229, -62.900261474924804)]
    [InlineData("BRSSO", -23.8002497, -45.397096, -23.848517723760576, -45.42737837738243)]
    [InlineData("CLCLR", -52.9038729, -70.1019457, -52.91144143257486, -70.16146643012543)]
    [InlineData("CNQZH", 21.733333, 108.5775, 21.681333082781116, 108.60174909876382)]
    [InlineData("CYKAR", 35.1421984, 32.8306905, 35.166639346309694, 32.77589414844731)]
    [InlineData("DEBRV", 53.5383237, 8.5707661, 53.572434170893196, 8.521405429669821)]
    [InlineData("EGPSD", 31.2744271, 32.3008625, 31.289659116406295, 32.35186885812131)]
    [InlineData("ESMOT", 36.714758, -3.5079181, 36.6859450687573, -3.486797631152814)]
    [InlineData("FRCER", 49.6538485, -1.6303096, 49.672893407785025, -1.6485239683552784)]
    [InlineData("FRNCE", 43.6976222, 7.2845975, 43.65327563415969, 7.2550373883427435)]
    [InlineData("FRURO", 49.4435766, 1.0668051, 49.41583956243615, 1.017107191529289)]
    [InlineData("GBCOL", 51.8483376, 0.9749159, 51.846581172389676, 0.9778773058198078)]
    [InlineData("GBIOG", 51.4294143, 0.7124169, 51.45551039664872, 0.7644258791374278)]
    [InlineData("GBLIV", 53.4152495, -3.0053148, 53.461244827943005, -3.042975879447667)]
    [InlineData("GBTHP", 51.428858, 0.6832209, 51.44448953103397, 0.7371787335865189)]
    [InlineData("GBWPT", 54.0969983, -6.2492581, 54.07066231951094, -6.1953469125554665)]
    [InlineData("INMDV", 22.8153668, 69.35, 22.782142567386064, 69.30003851115893)]
    [InlineData("JPMKW", 34.7150885, 137.3015272, 34.73341872552, 137.2547794535952)]
    [InlineData("JPOMZ", 34.5995619, 138.2360089, 34.623614374090316, 138.29097687695145)]
    [InlineData("KNBAS", 17.2919872, -62.7166805, 17.24178603520527, -62.683819534505176)]
    [InlineData("KRPUS", 35.0961163, 129.0336612, 35.04396523104186, 129.0518433174774)]
    [InlineData("MXZLO", 19.0556977, -104.3133942, 19.039925924107482, -104.35624061837244)]
    [InlineData("PLGDN", 54.39149, 18.67147, 54.43059354995422, 18.670322320422027)]
    [InlineData("PRHUC", 18.1607663, -65.7477011, 18.177459419330926, -65.69007003401121)]
    [InlineData("PTLIS", 38.6975, -9.1665, 38.68090784903967, -9.201102605223568)]
    [InlineData("RUZAR", 42.633966, 131.0851106, 42.61199601591187, 131.08620716877095)]
    [InlineData("SAJED", 21.47, 39.155, 21.447499999999998, 39.1019271126673)]
    [InlineData("TRIZT", 40.7594857, 29.9183559, 40.74224623797251, 29.86369732828071)]
    [InlineData("US9WA", 47.4147997, -123.1314891, 47.459899763134516, -123.09191658042816)]
    [InlineData("USANZ", 38.019, -121.812, 38.03341573412201, -121.87007867061007)]
    [InlineData("USCCJ", 37.2651176, -76.020279, 37.28128687994717, -76.0774380790223)]
    [InlineData("USCP4", 48.86419, -122.7524382, 48.80556527591568, -122.76521089454883)]
    [InlineData("USNTD", 34.1481911, -119.2052309, 34.10125074353386, -119.2407338086838)]
    [InlineData("USTPA", 27.9170463, -82.4452026, 27.859352665189792, -82.45952229724804)]
    public async Task Mixed_routes_preserve_the_exact_water_endpoints(
        string code,
        double portLatitude,
        double portLongitude,
        double gpsLatitude,
        double gpsLongitude
    ) {
        var port = new GeoPoint(portLatitude, portLongitude);
        var gps = new GeoPoint(gpsLatitude, gpsLongitude);
        var requestGps = gps with { IsCoordinateEndpoint = true };
        var router = Router.Value;
        foreach (var inbound in new[] { false, true })
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var route = await router.GetRouteAsync(inbound ? [requestGps, port] : [port, requestGps], deadline.Token);
            Assert.False(route.ValidationUncertain, code);
            Assert.DoesNotContain(route.Points, point => point.IsPortReference);
            Assert.Equal(inbound ? gps : port, route.Points[0]);
            Assert.Equal(inbound ? port : gps, route.Points[^1]);
        }
    }

    [Xunit.Trait("Suite", "Exceptions")]
    [Fact]
    public async Task Colne_approach_rejects_the_original_upstream_point_inside_the_bank_margin()
    {
        var oldPin = new GeoPoint(51.8772013, 0.9341916) { IsCoordinateEndpoint = true };
        var approach = new GeoPoint(51.846581172389676, 0.9778773058198078) { IsCoordinateEndpoint = true };
        var router = Router.Value;
        Assert.False(Coastal.StrictGeography.Shared.CanTravel(oldPin, oldPin));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await Assert.ThrowsAsync<Exceptions.MaritimeRouteUnavailableException>(
            () => router.GetRouteAsync([oldPin, approach], deadline.Token)
        );
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData("ARUSH–ARSSN", -54.8171661, -68.2987037, -53.166667, -68.5)]
    [InlineData("BRSSO–BRSSZ", -23.8002497, -45.397096, -23.95, -46.3)]
    [InlineData("DEBRV–DEWVN", 53.5383237, 8.5707661, 53.533333, 8.166667)]
    [InlineData("GBIOG–GBLON", 51.4294143, 0.7124169, 51.5, -0.0833329999999)]
    [InlineData("BRSSO", -23.8002497, -45.397096, -23.016667, -44.316667)]
    [InlineData("FRURO", 49.4435766, 1.0668051, 50.066667, 1.366667)]
    [InlineData("GBCOL", 51.8483376, 0.9749159, 51.95, 1.283333)]
    [InlineData("JPMKW", 34.7150885, 137.3015272, 34.816667, 137.216667)]
    [InlineData("PLGDN", 54.39149, 18.67147, 54.633333, 19.9)]
    [InlineData("PTLIS", 38.6975, -9.1665, 37.95, -8.866667)]
    [InlineData("USANZ", 38.019, -121.812, 38.033333, -122.133333)]
    [InlineData("USNTD", 34.1481911, -119.2052309, 34.383333, -119.516667)]
    public async Task Checked_water_line_reaches_the_saved_pin_in_both_directions(
        string code,
        double latitude,
        double longitude,
        double partnerLatitude,
        double partnerLongitude
    ) {
        var marker = new GeoPoint(latitude, longitude);
        var partner = new GeoPoint(partnerLatitude, partnerLongitude);
        var router = Router.Value;
        foreach (var inbound in new[] { false, true })
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var route = await router.GetRouteAsync(inbound ? [partner, marker] : [marker, partner], deadline.Token);
            Assert.False(route.ValidationUncertain, code);
            var water = route.Points.Where(point => !point.IsPortReference).ToArray();
            Assert.True(water.Length >= 2, code);
            Assert.Equal(marker, inbound ? water[^1] : water[0]);
        }
    }
}
