using Microsoft.VisualBasic.FileIO;
using Passage.Routing.Approaches;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace Passage.Routing.Tests;

// Exercise the production route service with named ports in both directions.
[Trait("Category", "PortRegression")]
public sealed class PortRegressionTests(
    PortRoutingFixture fixture,
    ITestOutputHelper output
) : IClassFixture<PortRoutingFixture>
{
    private static readonly Lazy<Dictionary<string, string[]>> Controls = new(
        () => File.ReadLines(Path.Combine(AppContext.BaseDirectory, "port-controls.csv"))
            .Skip(1)
            .Select(line => line.Split(','))
            .ToDictionary(fields => fields[0])
    );

    public static IEnumerable<object[]> Directions()
    {
        var controls = new Dictionary<string, string[]>(Controls.Value);
        using var list = new TextFieldParser(Path.Combine(AppContext.BaseDirectory, "regression list.csv"));
        list.SetDelimiters(",");
        list.ReadFields();
        var codes = new HashSet<string>();
        while (!list.EndOfData)
        {
            var code = list.ReadFields()![0];
            Assert.True(codes.Add(code), $"Duplicate port {code}");
            if (code == "DEKIE")
            {
                continue;
            }
            Assert.True(controls.Remove(code, out _), $"Missing control for {code}");
            yield return [code, "Inbound"];
            yield return [code, "Outbound"];
        }
        Assert.Empty(controls);
        Assert.Equal(265, codes.Count);
    }

    [Theory]
    [MemberData(nameof(Directions))]
    public async Task PortBuildsBothWays(string code, string direction)
    {
        var fields = Controls.Value[code];
        var port = Point(fields[1], fields[2]);
        var control = Point(fields[4], fields[5]);
        Assert.NotEqual(code, fields[3]);
        GeoPoint[] stops = direction == "Inbound" ? [control, port] : [port, control];
        using var auditCase = OpenSeaClearanceDiagnostics.BeginCase($"{code}:{direction}");
        var stopwatch = Stopwatch.StartNew();
        var captureEnabled = Environment.GetEnvironmentVariable("PASSAGE_PORT_REGRESSION_CAPTURE") == "1";
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var route = await fixture.Service.GetRouteAsync(stops, deadline.Token);
            stopwatch.Stop();
            Assert.True(
                route.Points.Count >= 2 && route.DistanceNauticalMiles is > 0 and < double.PositiveInfinity,
                $"{code} {direction} returned an empty or invalid route."
            );
            var water = WaterRouteGeometry.Points(route.Points);
            Assert.True(water.Count >= 2);
            Assert.Equal(stops[0].Latitude, route.Points[0].Latitude, 7);
            Assert.Equal(stops[0].Longitude, route.Points[0].Longitude, 7);
            Assert.Equal(stops[1].Latitude, route.Points[^1].Latitude, 7);
            Assert.Equal(stops[1].Longitude, route.Points[^1].Longitude, 7);
            Assert.Equal(route.Points[route.Points[0].IsPortReference ? 1 : 0], water[0]);
            Assert.Equal(route.Points[route.Points[^1].IsPortReference ? ^2 : ^1], water[^1]);
            Assert.False(water[0].IsPortReference);
            Assert.False(water[^1].IsPortReference);
            if (OpenSeaClearanceConfiguration.Mode == OpenSeaClearanceConfiguration.ModeValue.Enabled)
            {
                Assert.Contains(
                    OpenSeaClearanceDiagnostics.CurrentEvents,
                    decision => decision.Decision is "accepted-changed" or "accepted-unchanged" or "fallback"
                );
            }
            var verifiedFairway = stops
                .Select(PortApproachCatalog.VerifiedFairway)
                .FirstOrDefault(approach => approach is not null);
            if (verifiedFairway is { } fairway)
            {
                // Ports sharing a river join at the downstream junction before the offshore gateway.
                var shared = PortApproachCatalog.SharedHarbourApproach(stops[0], stops[1]);
                Assert.True(
                    shared is not null
                        ? water.SequenceEqual(shared)
                        : ContainsSubsequence(water, fairway.Guide) || ContainsSubsequence(water, fairway.Guide.Reverse().ToArray()),
                    $"{code} {direction} did not preserve its source-verified fairway guide."
                );
                Assert.Contains(
                    OpenSeaClearanceDiagnostics.CurrentEvents,
                    decision => decision.Decision == "verified-fairway-exemption" && decision.Details!.Contains(fairway.Source, StringComparison.Ordinal)
                );
            }
            if (captureEnabled)
            {
                output.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            code,
                            partnerCode = fields[3],
                            direction,
                            mode = Environment.GetEnvironmentVariable("PASSAGE_OPEN_SEA_CLEARANCE_MODE") ?? "Enabled(default)",
                            strictNewSystemOnly = Environment.GetEnvironmentVariable("PASSAGE_REQUIRE_GLOBAL_ROUTE") == "1",
                            input = stops,
                            points = route.Points,
                            waterPoints = water,
                            distanceNauticalMiles = route.DistanceNauticalMiles,
                            elapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
                            decisionEvents = OpenSeaClearanceDiagnostics.CurrentEvents
                        }
                    )
                );
            }
        }
        catch (Exception exception)
        {
            stopwatch.Stop();
            if (captureEnabled)
            {
                output.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            code,
                            partnerCode = fields[3],
                            direction,
                            mode = Environment.GetEnvironmentVariable("PASSAGE_OPEN_SEA_CLEARANCE_MODE") ?? "Enabled(default)",
                            strictNewSystemOnly = Environment.GetEnvironmentVariable("PASSAGE_REQUIRE_GLOBAL_ROUTE") == "1",
                            input = stops,
                            elapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
                            errorType = exception.GetType().FullName,
                            error = exception.Message,
                            decisionEvents = OpenSeaClearanceDiagnostics.CurrentEvents
                        }
                    )
                );
            }
            throw;
        }
    }

    private static GeoPoint Point(string latitude, string longitude) =>
        new(double.Parse(latitude, CultureInfo.InvariantCulture), double.Parse(longitude, CultureInfo.InvariantCulture));

    private static bool ContainsSubsequence(IReadOnlyList<GeoPoint> points, IReadOnlyList<GeoPoint> guide)
    {
        for (var start = 0; start <= points.Count - guide.Count; start++)
        {
            if (guide.Select((point, offset) => points[start + offset] == point).All(equal => equal)) return true;
        }
        return false;
    }
}
