using System.Diagnostics;
using Passage.Routing;
using Passage.Routing.Approaches;
using Passage.Routing.Contracts;
using Passage.Routing.Exceptions;

using System.Runtime.InteropServices;
using Passage.Routing.Coastal;

var parallelism = int.Parse(args.FirstOrDefault(x => x.StartsWith("--parallel=", StringComparison.Ordinal))?[11..] ?? "1");
if (parallelism is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(parallelism));
var indexed = args.Contains("--indexed");
var process = Process.GetCurrentProcess();
var policy = OpenSeaClearanceConfiguration.Mode;
Console.WriteLine($"Revision={Environment.GetEnvironmentVariable("ROUTING_REVISION") ?? "working-tree"} " +
    $"runtime={RuntimeInformation.FrameworkDescription} os={RuntimeInformation.OSDescription} arch={RuntimeInformation.ProcessArchitecture} " +
    $"engine={RoutingData.EngineVersion} data={RoutingData.Version} mode={policy} dataset={GlobalLandIndex.Version} workers={parallelism}");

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

var repetitions = int.Parse(args.FirstOrDefault(value => value.StartsWith("--runs=", StringComparison.Ordinal))?[7..] ?? "2");
if (repetitions < 1) throw new ArgumentOutOfRangeException(nameof(repetitions));
Console.WriteLine($"Runtime {Environment.Version}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, engine {RoutingData.EngineVersion}, data {RoutingData.Version}");
if (args.Contains("--prepare"))
{
    var verification = Stopwatch.StartNew();
    var (_, digest) = await ShorelineCache.PrepareAsync(ShorelineCache.DefaultDirectory, allowDownload: false, preferPublished: true);
    Console.WriteLine($"Verified index={digest} elapsedMs={verification.Elapsed.TotalMilliseconds:F2}");
    return;
}

var start = Stopwatch.StartNew();
var router = indexed ? await MaritimeRouteService.CreateAsync() : MaritimeRouteService.CreateDefault();
Console.WriteLine($"Cold initialization: {start.Elapsed.TotalMilliseconds:F2} ms; factory={(indexed ? "indexed" : "default")}; peakBytes={process.PeakWorkingSet64}");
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
    var measurements = new List<double>();
    var failures = 0;
    for (var i = 0; i < repetitions; i++)
    {
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = router.CalculateRoute(stops, budget.Token);
            stopwatch.Stop();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (i > 0) measurements.Add(stopwatch.Elapsed.TotalMilliseconds);
            if (i == 0) Console.WriteLine($"Initial call: {name}; phase=first-use; timeoutSeconds=30");
            Console.WriteLine($"{name} {i + 1}: {stopwatch.Elapsed.TotalMilliseconds:F2} ms; {result.DistanceNauticalMiles:F3} nm; uncertain={result.Legs.Any(leg => leg.ValidationUncertain)}; allocated={bytes}; validation={string.Join(",", result.Legs.Select(leg => leg.ValidationStatus))}");
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            Console.WriteLine($"{name} {i + 1}: timeout; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F2}");
            failures++;
            Environment.ExitCode = 1;
        }
        catch (MaritimeRouteUnavailableException exception)
        {
            failures++;
            Environment.ExitCode = 1;
            Console.WriteLine($"{name} {i + 1}: {exception.Reason}; {stopwatch.Elapsed.TotalMilliseconds:F2} ms");
        }
    }
    Console.WriteLine($"{name} attempts={repetitions} successes={repetitions - failures} failures={failures}");
    if (measurements.Count > 0)
    {
        measurements.Sort();
        double Percentile(double p) => measurements[(int)Math.Ceiling(p * measurements.Count) - 1];
        Console.WriteLine($"{name} warm samples={measurements.Count} median={Percentile(.5):F2} ms p95={Percentile(.95):F2} ms peak={Process.GetCurrentProcess().PeakWorkingSet64}");
    }
}

if (parallelism > 1)
{
    var before = GC.GetTotalAllocatedBytes(true);
    var batch = Stopwatch.StartNew();
    var tasks = Enumerable.Range(0, parallelism).Select(worker => Task.Run(() =>
    {
        var (name, stops) = cases[worker % cases.Length];
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var started = Stopwatch.GetTimestamp();
        try
        {
            var route = router.CalculateRoute(stops, deadline.Token);
            return (worker, name, elapsed: Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                result: string.Join(",", route.Legs.Select(leg => leg.ValidationStatus)), distance: (double?)route.DistanceNauticalMiles);
        }
        catch (Exception error) when (error is MaritimeRouteUnavailableException ||
            error is OperationCanceledException && deadline.IsCancellationRequested)
        {
            string reason = error is MaritimeRouteUnavailableException unavailable ? unavailable.Reason.ToString() : "timeout";
            return (worker, name, elapsed: Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                result: reason, distance: (double?)null);
        }
    })).ToArray();
    var outcomes = await Task.WhenAll(tasks);
    batch.Stop();
    var bytes = GC.GetTotalAllocatedBytes(true) - before;
    var failed = outcomes.Count(outcome => outcome.distance is null);
    foreach (var outcome in outcomes)
        Console.WriteLine($"Worker {outcome.worker}: {outcome.name} {outcome.elapsed:F2} ms; result={outcome.result}; distanceNm={outcome.distance:F3}");
    Console.WriteLine($"Parallel attempts={parallelism} failures={failed} batchMs={batch.Elapsed.TotalMilliseconds:F2} allocated={bytes} peakBytes={process.PeakWorkingSet64}");
    if (failed > 0) Environment.ExitCode = 1;
}
