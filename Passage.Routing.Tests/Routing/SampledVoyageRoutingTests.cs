using System.Text.Json;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Guards the successful routes from a seeded sample across major sailing regions.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class SampledVoyageRoutingTests
{
    private static readonly IReadOnlyDictionary<string, SampledVoyage> Samples = LoadSamples();

    public static IEnumerable<object[]> CheckedVoyageIds => Samples.Values
        .Where(sample => sample.MaximumNauticalMiles is not null)
        .Select(sample => new object[] { sample.Id });

    public static IEnumerable<object[]> UnavailableTerminalIds => Samples.Values
        .Where(sample => sample.TerminalFailure is not null)
        .Select(sample => new object[] { sample.Id });

    [Xunit.Trait("Suite", "Exceptions")]
    [Theory]
    [MemberData(nameof(UnavailableTerminalIds))]
    public async Task Sampled_voyage_reports_unavailable_when_it_cannot_reach_its_terminal(string id)
    {
        var sample = Samples[id];
        var arrival = sample.Arrival with { IsCoordinateEndpoint = sample.ArrivalIsCoordinate };
        var router = MaritimeRouteService.CreateWarmedDefault();
        foreach (var reverse in new[] { false, true })
        {
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var failure = await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(
                () => router.GetRouteAsync(reverse ? [arrival, sample.Departure] : [sample.Departure, arrival], budget.Token)
            );
            Assert.Equal(sample.TerminalFailure, failure.Reason.ToString());
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [MemberData(nameof(CheckedVoyageIds))]
    public async Task Sampled_voyage_preserves_both_endpoints_and_stays_on_water(string id)
    {
        var sample = Samples[id];
        var router = MaritimeRouteService.CreateWarmedDefault();
        var coastline = MaritimeNetworkLoader.LoadDefault().Coastline!;
        var arrival = sample.Arrival with { IsCoordinateEndpoint = sample.ArrivalIsCoordinate };
        foreach (var reverse in new[] { false, true })
        {
            var start = reverse ? arrival : sample.Departure;
            var end = reverse ? sample.Departure : arrival;
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var result = await router.GetRouteAsync([start, end], budget.Token);

            AssertEndpoint(start, result.Points[0]);
            AssertEndpoint(end, result.Points[^1]);
            Assert.DoesNotContain(result.Points.Skip(1).SkipLast(1), point => point.IsPortReference);
            var water = WaterRouteGeometry.Points(result.Points);
            Assert.True(water.Count >= 2, id);
            var distance = Assert.IsType<double>(result.DistanceNauticalMiles);
            Assert.InRange(distance, 0.001, sample.MaximumNauticalMiles!.Value);
            Assert.Equal(GeographicDistance.NauticalMiles(water), distance, 7);

            var strict = start.IsCoordinateEndpoint || end.IsCoordinateEndpoint;
            for (var index = 1; index < water.Count; index++)
            {
                var a = water[index - 1];
                var b = water[index];
                var clear = strict ? StrictGeography.Shared.CanTravel(a, b) : coastline.CanTravel(a, b);
                Assert.True(clear, $"{id} reverse={reverse}: {a} to {b}");
            }
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Piraeus_directory_reference_connects_through_the_Zea_marina_entrance(bool reverse)
    {
        var sample = Samples["GRPIR-GPS"];
        var gps = sample.Arrival with { IsCoordinateEndpoint = true };
        var router = MaritimeRouteService.CreateWarmedDefault();
        var result = await router.GetRouteAsync(reverse ? [gps, sample.Departure] : [sample.Departure, gps], default);
        var points = reverse ? result.Points.Reverse().ToArray() : result.Points.ToArray();
        Assert.False(result.ValidationUncertain);
        Assert.Equal(sample.Departure with { IsPortReference = true }, points[0]);
        AssertEndpoint(gps, points[^1]);
        var water = WaterRouteGeometry.Points(points);
        // Esri World Imagery, 2026-12-27. The anchor lies inside the basin and the first
        // chord must pass between the north pier and the southern breakwater.
        Assert.InRange(water[0].Latitude, 37.9323, 37.9327);
        Assert.InRange(water[0].Longitude, 23.6493, 23.6498);
        Assert.InRange(GeographicDistance.Kilometers(sample.Departure, water[0]), 0, 0.15);
        var shore = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared).ForSearch();
        foreach (var (a, b) in water.Zip(water.Skip(1)))
        {
            Assert.True(StrictGeography.Shared.CanTravel(a, b));
            Assert.True(shore.IsClear(a, b, 0, default));
        }
        var exit = water.Zip(water.Skip(1)).First(edge => edge.First.Longitude < 23.651 && edge.Second.Longitude >= 23.651);
        var ratio = (23.651 - exit.First.Longitude) / (exit.Second.Longitude - exit.First.Longitude);
        Assert.InRange(exit.First.Latitude + ratio * (exit.Second.Latitude - exit.First.Latitude), 37.93225, 37.9328);
    }

    private static void AssertEndpoint(GeoPoint expected, GeoPoint actual)
    {
        Assert.Equal(expected.Latitude, actual.Latitude);
        Assert.InRange(Math.Abs(Math.IEEERemainder(actual.Longitude - expected.Longitude, 360)), 0, 1e-9);
        if (expected.IsCoordinateEndpoint)
        {
            Assert.False(actual.IsPortReference);
        }
    }

    private static IReadOnlyDictionary<string, SampledVoyage> LoadSamples()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sampled-voyage-routes.json");
        using var fixture = JsonDocument.Parse(File.ReadAllText(path));
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var cases = fixture.RootElement.GetProperty("cases").Deserialize<SampledVoyage[]>(options);
        return (cases ?? throw new InvalidDataException("The sampled voyage fixture is empty.")).ToDictionary(sample => sample.Id);
    }

    // Holds the fixed endpoints and the detour limit for one reproducible sampled voyage.
    private sealed record SampledVoyage(
        string Id,
        GeoPoint Departure,
        GeoPoint Arrival,
        bool ArrivalIsCoordinate,
        double? MaximumNauticalMiles,
        string? TerminalFailure
    );
}
