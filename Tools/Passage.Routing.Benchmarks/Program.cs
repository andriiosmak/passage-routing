using System.Diagnostics;
using Passage.Routing;
using Passage.Routing.Approaches;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;

// Measures repeatable offline routing workloads and the approach membership hot path.
if (args.Contains("--waypoints"))
{
    GeoPoint[] points = [new(-36.779, 174.82), new(-30, -140), new(59.334, 18.051)];
    const int iterations = 100_000;
    for (var i = 0; i < 2; i++)
    {
        var hits = 0;
        var stopwatch = Stopwatch.StartNew();
        for (var j = 0; j < iterations; j++)
        {
            if (PortApproachCatalog.IsApproachWaypoint(points[j % points.Length]))
            {
                hits++;
            }
        }
        Console.WriteLine($"Waypoint lookup {i + 1}: {stopwatch.Elapsed.TotalMilliseconds:F2} ms; {hits} hits");
    }
    return;
}

var start = Stopwatch.StartNew();
var router = MaritimeRouteService.CreateDefault();
Console.WriteLine($"Cold initialization: {start.Elapsed.TotalMilliseconds:F2} ms");
(string Name, RouteStop[] Stops)[] cases =
[
    ("Auckland–Tauranga", [RouteStop.Port(-36.83851, 174.77164), RouteStop.Port(-37.633333, 176.166667)]),
    ("Stockholm–Tallinn", [RouteStop.Port(59.333333, 18.05), RouteStop.Port(59.450128, 24.766676)]),
    ("Nanjing–Nantong", [RouteStop.Port(32.083333, 118.75), RouteStop.Port(32, 120.8)]),
    ("Offshore", [RouteStop.Coordinate(-30, -140), RouteStop.Coordinate(-30, -139)]),
    ("Multi-stop", [RouteStop.Coordinate(-30, -140), RouteStop.Coordinate(-30, -139), RouteStop.Coordinate(-30, -138)])
];
foreach (var (name, stops) in cases)
{
    for (var i = 0; i < 2; i++)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = router.CalculateRoute(stops, budget.Token);
            Console.WriteLine($"{name} {i + 1}: {stopwatch.Elapsed.TotalMilliseconds:F2} ms; {result.DistanceNauticalMiles:F3} nm");
        }
        catch (MaritimeRouteUnavailableException exception)
        {
            Console.WriteLine($"{name} {i + 1}: {exception.Reason}; {stopwatch.Elapsed.TotalMilliseconds:F2} ms");
        }
    }
}
