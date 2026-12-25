# Offline routing benchmarks

Run from the repository root in Release configuration.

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
