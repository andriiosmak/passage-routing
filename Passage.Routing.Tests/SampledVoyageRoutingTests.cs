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
public sealed class SampledVoyageRoutingTests
{
    private static readonly IReadOnlyDictionary<string, SampledVoyage> Samples = LoadSamples();

    public static IEnumerable<object[]> CheckedVoyageIds => Samples.Values
        .Where(sample => sample.MaximumNauticalMiles is not null)
        .Select(sample => new object[] { sample.Id });

    public static IEnumerable<object[]> UnavailableTerminalIds => Samples.Values
        .Where(sample => sample.TerminalFailure is not null)
        .Select(sample => new object[] { sample.Id });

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
