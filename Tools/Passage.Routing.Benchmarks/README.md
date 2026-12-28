# Offline routing benchmarks

Run from the repository root in Release configuration.
Use --indexed for indexed startup and --runs=101 for one first-use and 100 warm samples per voyage.
Run fresh processes for cold measurements. Use the same machine, .NET runtime and verified data.
Compare latency, allocations, peak working set, uncertainty, distance and every failure across revisions.
The first sample per voyage is excluded from successful warm percentiles.

```sh
dotnet run -c Release --project Tools/Passage.Routing.Benchmarks
dotnet run -c Release --project Tools/Passage.Routing.Benchmarks -- --waypoints
```

The first command reports cold initialization, route latency and distance for
representative harbour, river, offshore and multi-stop routes. The second
measures 100,000 mixed approach-waypoint hits and misses twice, including a
warm pass. These are local Stopwatch measurements for quick comparison;
they are not statistically rigorous microbenchmarks.

On the development Mac, the warm waypoint pass changed from 121.05 ms to
4.77 ms after replacing repeated catalogue scans with a frozen set. Both runs
found 33,334 hits. All five route distances matched to 0.001 nautical miles.
Route latency varied between runs, so the measurements establish a local
membership improvement without establishing an overall route speedup.


### Phase and batch evidence

Set `ROUTING_REVISION` to the source revision and retain the working-tree diff.
Use a fresh process with a pre-provisioned index for each run. Keep case order,
machine load and policy fixed across revisions. The initialization timer starts
inside the process. Shell time also includes runtime launch and teardown.

```sh
dotnet build Tools/Passage.Routing.Benchmarks -c Release
dotnet run --no-build -c Release --project Tools/Passage.Routing.Benchmarks -- --prepare
dotnet run --no-build -c Release --project Tools/Passage.Routing.Benchmarks -- --indexed --runs=21 --parallel=4
```

Preparation verifies local contents and emits the pinned digest with no network
transfer. Indexed startup verifies the data it actually uses. Record it separately
from the first call and the later per-case successful samples. The optional
concurrent batch runs once after warm-up on the same service. Its allocation
count is process-wide, while sequential samples use their own worker thread.
The 30-second limits apply per operation. The process exits unsuccessfully if a
route fails. A missing peak or a zero peak is an unavailable measurement.
