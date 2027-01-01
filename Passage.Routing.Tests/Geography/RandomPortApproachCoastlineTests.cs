using System.Text.Json;
using GeoPoint = Passage.Routing.Contracts.GeoPoint;
using NetTopologySuite.Geometries;
using Passage.Routing.Coastal;
using Passage.Routing.Exceptions;
using Passage.Routing.Geography;
using Passage.Routing.Network;
using Xunit;

namespace Passage.Routing.Tests;

// Verifies the actual returned water line against frozen independent coastline control areas.
[Collection(nameof(WarmedRoutingCollection))]
[Xunit.Trait("Category", "Geography")]
public sealed class RandomPortApproachCoastlineTests
{
    private static readonly Lazy<MaritimeNetwork> Network = new(MaritimeNetworkLoader.LoadDefault);

    public static IEnumerable<object[]> Directions
    {
        get
        {
            foreach (var port in Controls.Cases)
            {
                yield return [port.Code, false];
                yield return [port.Code, true];
            }
        }
    }

    public static IEnumerable<object[]> MixedDirections
    {
        get
        {
            foreach (var port in Controls.Cases.Where(port => port.ExpectedAnchor is not null))
            {
                yield return [port.Code, false];
                yield return [port.Code, true];
            }
        }
    }

    private static ControlFile Controls => JsonSerializer.Deserialize<ControlFile>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "random-port-approach-controls.json")),
        new JsonSerializerOptions(JsonSerializerDefaults.Web)
    )!;

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [MemberData(nameof(Directions))]
    public async Task Public_water_geometry_avoids_archived_land_and_reaches_the_port(string code, bool arrival)
    {
        var fixture = Controls.Cases.Single(candidate => candidate.Code == code);
        var port = fixture.Port;
        var offshore = fixture.Offshore;
        var network = Network.Value;
        var router = new MaritimeRouteService(network);
        var timeoutSeconds = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ? 20 : 10;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        Passage.Routing.Contracts.MaritimeRouteResult route;
        try
        {
            route = await router.GetRouteAsync(
                arrival ? [offshore, port] : [port, offshore],
                deadline.Token
            );
            deadline.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException error) when (
            deadline.IsCancellationRequested && error.CancellationToken == deadline.Token)
        {
            // A validation exception or unrelated cancellation is never a CI timeout.
            throw new TimeoutException($"Route test deadline expired after {timeoutSeconds}s for {code}.", error);
        }
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.True(water.Count >= 2);
        var marker = arrival ? route.Points[^1] : route.Points[0];
        var terminal = arrival ? water[^1] : water[0];
        var offshoreEnd = arrival ? water[0] : water[^1];
        Assert.Equal(port.Latitude, marker.Latitude, 8);
        Assert.Equal(port.Longitude, marker.Longitude, 8);
        Assert.Equal(offshore.Latitude, offshoreEnd.Latitude, 8);
        Assert.Equal(offshore.Longitude, offshoreEnd.Longitude, 8);
        Assert.InRange(GeographicDistance.Kilometers(port, terminal), 0, 5);
        if (fixture.ExpectedAnchor is not null)
        {
            Assert.InRange(GeographicDistance.Kilometers(fixture.ExpectedAnchor, terminal), 0, 0.3);
        }
        foreach (var gate in fixture.ApproachGates ?? [])
        {
            Assert.Contains(water.Zip(water.Skip(1)), segment => GeographicDistance.SegmentKilometers(gate, segment.First, segment.Second) < 0.3);
        }
        if (fixture.PinOnLand)
        {
            Assert.True(marker.IsPortReference, $"{code}: the archived port pin is on land and must remain a directory reference.");
            Assert.NotEqual(port, terminal);
        }
        // The frozen rectangles are strictly inside the independently archived land source,
        // so the assertion survives corrections to the production land mask.
        var factory = new GeometryFactory();
        var line = factory.CreateLineString(water.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray());
        foreach (var bounds in fixture.LandBoxes)
        {
            var land = factory.ToGeometry(new Envelope(bounds[0], bounds[2], bounds[1], bounds[3]));
            Assert.False(land.Intersects(line), $"{code}: public water geometry crosses archived land {land}.");
        }
        Assert.True(network.Coastline!.IsWater(terminal), $"{code}: water endpoint is on land at {terminal}.");
        for (var index = 1; index < water.Count; index++)
        {
            Assert.True(network.Coastline.CanTravel(water[index - 1], water[index]), $"{code}: land crossing {water[index - 1]} → {water[index]}.");
        }
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [MemberData(nameof(MixedDirections))]
    public async Task Exact_offshore_coordinate_keeps_the_harbour_or_returns_a_clearance_error(string code, bool arrival)
    {
        var fixture = Controls.Cases.Single(candidate => candidate.Code == code);
        var coordinate = fixture.Offshore with { IsCoordinateEndpoint = true };
        // Measure route calculation separately from the one-time loading of geographic indexes.
        var network = Network.Value;
        _ = StrictGeography.Shared;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var route = await new MaritimeRouteService(network).GetRouteAsync(
                arrival ? [coordinate, fixture.Port] : [fixture.Port, coordinate],
                deadline.Token
            );
            deadline.Token.ThrowIfCancellationRequested();
            var water = WaterRouteGeometry.Points(route.Points);
            Assert.True(water.Count >= 2);
            var terminal = arrival ? water[^1] : water[0];
            var offshore = arrival ? water[0] : water[^1];
            Assert.InRange(GeographicDistance.Kilometers(fixture.ExpectedAnchor!, terminal), 0, 0.3);
            Assert.Equal(coordinate.Latitude, offshore.Latitude, 8);
            Assert.Equal(coordinate.Longitude, offshore.Longitude, 8);
            foreach (var (start, end) in water.Zip(water.Skip(1)))
            {
                Assert.True(StrictGeography.Shared.CanTravel(start, end), $"{code}: invalid strict segment {start} → {end}.");
            }
        }
        catch (MaritimeRouteUnavailableException error)
        {
            Assert.Equal(MaritimeRouteFailure.ValidationUncertain, error.Reason);
        }
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Feodosiia_to_the_Sea_of_Azov_clears_the_archived_strait_obstruction(bool reverse)
    {
        var fixture = Controls.Cases.Single(port => port.Code == "UAFEO");
        var azov = new GeoPoint(45.4315, 35.5575);
        var router = new MaritimeRouteService(Network.Value);
        _ = StrictGeography.Shared;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var route = await router.GetRouteAsync(
            reverse ? [azov, fixture.Port] : [fixture.Port, azov],
            deadline.Token
        );
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.InRange(GeographicDistance.Kilometers(fixture.ExpectedAnchor!, reverse ? water[^1] : water[0]), 0, 0.3);
        var factory = new GeometryFactory();
        var line = factory.CreateLineString(water.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray());
        double[][] archivedLand =
        [
            [36.626960455325545, 45.30690387940343, 36.62706831340202, 45.307011737479904],
            [36.62952940293048, 45.310380703439016, 36.629649402930475, 45.31050070343901],
            [36.60168574359864, 45.23579375719589, 36.60178574359864, 45.23589375719589]
        ];
        foreach (var bounds in archivedLand)
        {
            Assert.False(line.Intersects(factory.ToGeometry(new Envelope(bounds[0], bounds[2], bounds[1], bounds[3]))));
        }
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reni_and_Izmail_share_the_river_without_a_detour_to_the_sea(bool reverse)
    {
        var reni = Controls.Cases.Single(port => port.Code == "UARNI");
        var izmail = Controls.Cases.Single(port => port.Code == "UAIZM");
        var departure = reverse ? izmail : reni;
        var arrival = reverse ? reni : izmail;
        var router = new MaritimeRouteService(Network.Value);
        _ = StrictGeography.Shared;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var route = await router.GetRouteAsync(
            [departure.Port, arrival.Port],
            deadline.Token
        );
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.InRange(GeographicDistance.Kilometers(departure.ExpectedAnchor!, water[0]), 0, 0.3);
        Assert.InRange(GeographicDistance.Kilometers(arrival.ExpectedAnchor!, water[^1]), 0, 0.3);
        Assert.NotNull(route.DistanceNauticalMiles);
        Assert.InRange(route.DistanceNauticalMiles.Value, 20, 80);
        Assert.All(water, point => Assert.InRange(point.Longitude, 28.20, 28.90));
        foreach (var (start, end) in water.Zip(water.Skip(1)))
        {
            Assert.True(Network.Value.Coastline!.CanTravel(start, end));
        }
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData("UAIZM", false)]
    [InlineData("UAIZM", true)]
    [InlineData("UAUDY", false)]
    [InlineData("UAUDY", true)]
    public async Task Sulina_river_endpoints_follow_the_mapped_channel(string code, bool reverse)
    {
        var fixture = Controls.Cases.Single(port => port.Code == code);
        var river = code == "UAIZM" ? new GeoPoint(45.16025, 29.6755) : new GeoPoint(45.16277027, 29.727);
        var router = new MaritimeRouteService(Network.Value);
        _ = StrictGeography.Shared;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var route = await router.GetRouteAsync(reverse ? [river, fixture.Port] : [fixture.Port, river], deadline.Token);
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.True(water.Count >= 2);
        Assert.InRange(GeographicDistance.Kilometers(fixture.ExpectedAnchor!, reverse ? water[^1] : water[0]), 0, 0.3);
        var riverEndpoint = reverse ? water[0] : water[^1];
        Assert.Equal(river.Latitude, riverEndpoint.Latitude, 8);
        Assert.Equal(river.Longitude, riverEndpoint.Longitude, 8);
        var factory = new GeometryFactory();
        var line = factory.CreateLineString(water.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray());
        double[][] archivedLand =
        [
            [29.754551305003943, 45.16271, 29.75463130500394, 45.162789999999994],
            [29.701461588466117, 45.16632146811318, 29.701541588466114, 45.16640146811318],
            [29.69137625224731, 45.163950989448296, 29.691456252247306, 45.16403098944829],
            [29.709418399966864, 45.16665804500907, 29.70945161106144, 45.16669125610365]
        ];
        foreach (var bounds in archivedLand)
        {
            Assert.False(line.Intersects(factory.ToGeometry(new Envelope(bounds[0], bounds[2], bounds[1], bounds[3]))));
        }
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Legacy_Canaveral_directory_input_reaches_the_inner_harbour(bool arrival)
    {
        var directory = new GeoPoint(28.7, -80.616667);
        var innerHarbour = new GeoPoint(28.410001634, -80.61679249);
        var offshore = new GeoPoint(28.42475, -80.43475);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var route = await new MaritimeRouteService(Network.Value).GetRouteAsync(
            arrival ? [offshore, directory] : [directory, offshore],
            deadline.Token
        );
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.True(water.Count >= 2);
        var terminal = arrival ? water[^1] : water[0];
        Assert.InRange(GeographicDistance.Kilometers(innerHarbour, terminal), 0, 1);
        Assert.True(Network.Value.Coastline!.IsWater(terminal));
        for (var index = 1; index < water.Count; index++)
        {
            Assert.True(Network.Value.Coastline.CanTravel(water[index - 1], water[index]), $"Canaveral: land crossing {water[index - 1]} → {water[index]}.");
        }
    }

    [Xunit.Trait("Suite", "Geography")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Montreal_upstream_route_uses_the_South_Shore_Canal_and_its_locks(bool arrival)
    {
        var port = new GeoPoint(45.516667, -73.55);
        var upstream = new GeoPoint(45.3455, -73.86125);
        // Match API startup. The per-route deadline starts after the shoreline checksum and network load.
        var router = MaritimeRouteService.CreateWarmedDefault();
        var network = Network.Value;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var route = await router.GetRouteAsync(
            arrival ? [upstream, port] : [port, upstream],
            deadline.Token
        );
        var water = WaterRouteGeometry.Points(route.Points);
        Assert.True(water.Count >= 2);
        var terminal = arrival ? water[^1] : water[0];
        Assert.InRange(GeographicDistance.Kilometers(port, terminal), 0, 2);
        var upstreamEnd = arrival ? water[0] : water[^1];
        Assert.Equal(upstream.Latitude, upstreamEnd.Latitude, 8);
        Assert.Equal(upstream.Longitude, upstreamEnd.Longitude, 8);

        // Quebec's GRHQ water geometry places the entire rectangle on non-water, well away
        // from the nearest mapped water line or polygon. The old midstream shortcut crossed it.
        var factory = new GeometryFactory();
        var land = factory.ToGeometry(new Envelope(-73.631, -73.629, 45.430675825, 45.432675825));
        var line = factory.CreateLineString(water.Select(point => new Coordinate(point.Longitude, point.Latitude)).ToArray());
        Assert.False(land.Intersects(line), "Montreal upstream route crosses the independently mapped non-water area.");

        // An independently mapped canal bank must also prevent the shorter eastern bend shortcut.
        var canalBank = factory.ToGeometry(new Envelope(-73.504945253, -73.504645253, 45.465562775, 45.465862775));
        Assert.False(canalBank.Intersects(line), "Montreal upstream route cuts through the independently mapped canal bank.");

        // The Saint Lawrence Seaway's upstream South Shore Canal passes the Saint-Lambert and
        // Côte Sainte Catherine locks. Midpoint controls come from the archived OSM lock centrelines.
        var locks = new[] { new GeoPoint(45.49396795, -73.5173147), new GeoPoint(45.40804585, -73.56526995) };
        var segments = water.Zip(water.Skip(1));
        foreach (var control in locks)
        {
            Assert.Contains(segments, segment => GeographicDistance.SegmentKilometers(control, segment.First, segment.Second) <= 0.15);
        }
    }

    // Groups the frozen archive controls for every audited voyage.
    private sealed record ControlFile(ControlCase[] Cases);

    // Captures the original route inputs and fixed land control rectangles in geographic degrees.
    private sealed record ControlCase(
        string Code,
        GeoPoint Port,
        GeoPoint Offshore,
        bool PinOnLand,
        double[][] LandBoxes,
        GeoPoint? ExpectedAnchor,
        GeoPoint[]? ApproachGates
    );
}
