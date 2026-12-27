using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Xunit;

namespace Passage.Routing.Tests;

// Exercises the directory ports through IJmuiden to Hamburg and Antwerp with the API's mandatory index.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Routing")]
public sealed class AmsterdamFairwayTests
{
    private static readonly Lazy<MaritimeRouteService> Calculator = new(() => MaritimeRouteService.CreateIndexedDefault());

    [Xunit.Trait("Suite", "Routing")]
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Indexed_route_reaches_both_harbours(bool reverse, bool antwerp)
    {
        GeoPoint amsterdam = new(52.37955335, 4.91036138);
        GeoPoint destination = antwerp ? new(51.3501, 4.265278) : new(53.55, 9.933333);
        GeoPoint[] stops = reverse ? [destination, amsterdam] : [amsterdam, destination];
        using var scope = OpenSeaClearanceDiagnostics.BeginCase(antwerp ? "NLAMS-BEANR" : "NLAMS-DEHAM");
        var route = await Calculator.Value.GetRouteAsync(stops, CancellationToken.None);
        var water = route.Points.Where(point => !point.IsPortReference).ToArray();
        if (reverse) Array.Reverse(water);
        Assert.Equal(amsterdam, water[0]);

        Assert.Contains(water, point => point.Longitude < 4.5 && point.Latitude < 52.5);
        if (antwerp)
        {
            Assert.Equal(destination, water[^1]);
            Assert.Contains(water, point => point.Longitude < 3.5);
        }
        else
        {
            Assert.InRange(water[^1].Longitude, 9.92, 9.95);
            Assert.Contains(water, point => point.Longitude > 9.3 && point.Latitude > 53.8);
        }
        Assert.Contains(OpenSeaClearanceDiagnostics.CurrentEvents, e => e.Details?.Contains("indexLoaded=True; globallyClear=True") == true);
    }
}
