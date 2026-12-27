using GeoPoint = Passage.Routing.Contracts.GeoPoint;
using System.Text.Json;
using System.Text;
using Passage.Routing.Exceptions;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Compares the native router with fixed outputs from the pinned local JavaScript reference.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class MaritimeRouteGoldenTests
{
    public static IEnumerable<object[]> ReferenceRoutes()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/routes.json"));
        using var document = JsonDocument.Parse(json);
        Assert.Single(
            document.RootElement.GetProperty("routes").EnumerateArray(),
            route => route.GetProperty("name").GetString() == "auckland-odesa"
        );
        foreach (var route in document.RootElement.GetProperty("routes").EnumerateArray())
        {
            // The pinned reference contains the same-vertex bug; its unchanged error fixture is tested separately below.
            if (route.GetProperty("name").GetString() == "same-snap")
            {
                continue;
            }
            yield return [route.GetProperty("name").GetString()!, route.GetRawText()];
        }
    }

    [Xunit.Trait("Suite", "Routing")]
    [Fact]
    public async Task Distinct_Singapore_positions_no_longer_inherit_the_reference_same_snap_bug()
    {
        var service = new MaritimeRouteService(LoadLegacyNetwork());
        var route = await service.GetRouteAsync([new(1.26, 103.84), new(1.3, 103.9)], default);
        Assert.True(route.Points.Count >= 2);
        Assert.True(route.DistanceNauticalMiles > 0);
        Assert.NotEqual(route.Points[0], route.Points[^1]);
    }

    public static IEnumerable<object[]> ReferenceNetworks()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/networks.json"));
        using var document = JsonDocument.Parse(json);
        foreach (var route in document.RootElement.EnumerateArray()) yield return [route.GetProperty("name").GetString()!, route.GetRawText()];
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [MemberData(nameof(ReferenceRoutes))]
    public async Task Native_route_matches_the_local_reference(string name, string json)
    {
        using var document = JsonDocument.Parse(json);
        Assert.Equal(name, document.RootElement.GetProperty("name").GetString());
        if (name == "auckland-odesa")
        {
            Assert.False(document.RootElement.TryGetProperty("error", out _));
            Assert.True(document.RootElement.GetProperty("points").GetArrayLength() > 2);
            Assert.True(document.RootElement.GetProperty("distanceNauticalMiles").GetDouble() > 0);
        }
        await AssertMatchesAsync(new MaritimeRouteService(LoadLegacyNetwork()), document.RootElement);
    }

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [MemberData(nameof(ReferenceNetworks))]
    public async Task Synthetic_graph_matches_the_locked_dependency(string name, string json)
    {
        using var document = JsonDocument.Parse(json);
        Assert.Equal(name, document.RootElement.GetProperty("name").GetString());
        using var stream = new MemoryStream(
            Encoding.UTF8.GetBytes(document.RootElement.GetProperty("network").GetRawText())
        );
        var service = new MaritimeRouteService(MaritimeNetworkLoader.Load(stream));
        if (name == "arctic")
        {
            // The historical fixture snapped to an excluded edge and failed. The eligible
            // remainder is now a valid attachment, so the route must stay on that remainder.
            Assert.Equal("NoRouteError", document.RootElement.GetProperty("error").GetString());
            var route = await service.GetRouteAsync([new(0, 1), new(0, 3)], default);
            Assert.Equal(new GeoPoint[] { new(0, 2), new(0, 3) }, route.Points);
            Assert.InRange(route.DistanceNauticalMiles!.Value, 60, 60.1);
            return;
        }
        await AssertMatchesAsync(service, document.RootElement);
    }

    // Historical parity fixtures protect the graph algorithm, not the corrected production coastline geometry.
    private static MaritimeNetwork LoadLegacyNetwork()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures/marnet-100km.geojson"));
        return MaritimeNetworkLoader.Load(stream);
    }

    private static async Task AssertMatchesAsync(IMaritimeRouteService service, JsonElement route)
    {
        var stops = route.GetProperty("stops").Deserialize<GeoPoint[]>(
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        )!;
        if (route.TryGetProperty("error", out var error))
        {
            Assert.Equal("NoRouteError", error.GetString());
            await Assert.ThrowsAsync<MaritimeRouteUnavailableException>(() => service.GetRouteAsync(stops, default));
            return;
        }
        var expected = route.GetProperty("points").Deserialize<GeoPoint[]>(
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        )!;
        var actual = await service.GetRouteAsync(stops, default);
        Assert.Equal(expected.Length, actual.Points.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.InRange(Math.Abs(expected[i].Latitude - actual.Points[i].Latitude), 0, 1e-9);
            Assert.InRange(Math.Abs(expected[i].Longitude - actual.Points[i].Longitude), 0, 1e-9);
        }
        var distance = route.GetProperty("distanceNauticalMiles").GetDouble();
        Assert.NotNull(actual.DistanceNauticalMiles);
        Assert.InRange(Math.Abs(distance - actual.DistanceNauticalMiles.Value), 0, Math.Max(1e-6, distance * 1e-9));
    }
}
