# Passage.Routing

Calculate approximate maritime routes and distances in nautical miles with .NET 10.
Includes a shipping network, port approaches and global shoreline checks.
For planning and reference only. Unsuitable for navigation.

## Install

```sh
dotnet add package Passage.Routing --version 0.11.3
```

The first build downloads the [1.47 GB shoreline index](https://github.com/andriiosmak/passage-routing/releases/tag/data-2026.12.22)
and verifies its SHA-256 checksum. Later builds reuse the same dataset under
`~/.passage/routing`. Restore alone installs the package. Routing works offline
once the data is available.

The port-code examples use the current source tree. To try them from a sibling
console project, reference the local project in place of the packaged dependency.

```sh
dotnet add reference ../passage-routing/Passage.Routing/Passage.Routing.csproj
```

## Upgrading from 0.10.x

The route service retains its existing call signatures. **Stored stops now
require an explicit `Kind` when read with System.Text.Json.** For a known berth,
rebuild the stop with `RouteStop.Port`. For an exact GPS fix, use
`RouteStop.Coordinate`. If the old record contains only latitude and longitude,
recover the original intent from the request or discard the cached entry.
A coordinate alone cannot distinguish a directory marker from a fixed stop.

Check each leg before displaying or caching it. Only `IndexedClear` confirms
that the selected water path passed the indexed checks. Treat older results with
`Unknown` status as unverified. Strict routing can throw
`MaritimeRouteUnavailableException` with reason `ValidationUncertain` when
coverage is incomplete or the candidate conflicts with land. The compatibility
service can return a flagged result. See the validation and caching guidance below.

## Calculate a route

```csharp
using Passage.Routing;
using Passage.Routing.Contracts;

var router = await MaritimeRouteService.CreateAsync();
var route = router.CalculateRoute([
    RouteStop.Port(59.333333, 18.05),     // Stockholm
    RouteStop.Port(59.450128, 24.766676)  // Tallinn
]);

foreach (var leg in route.Legs)
{
    if (leg.ValidationUncertain || leg.ValidationStatus != RouteValidationStatus.IndexedClear)
    {
        Console.WriteLine($"Review needed: {leg.ValidationStatus}");
        continue;
    }
    Console.WriteLine($"{leg.DistanceNauticalMiles:F1} nautical miles");
}
```

Create the router once at startup and reuse it. Initialization opens the index
and loads the network and geography. Use `RouteStop.Coordinate` for an exact
position or `RouteStop.Port` for a port that may need a nearby water access point.
Draw each leg’s `WaterPoints` separately.

## Route through five ports

Pass stops in visit order. The router calculates one leg per consecutive pair.
If any leg fails, the call throws and the whole itinerary fails.

```csharp
var voyage = router.CalculateRoute([
    RouteStop.Port("SESTO"), // Stockholm
    RouteStop.Port("EETLL"), // Tallinn
    RouteStop.Port("FIHEL"), // Helsinki
    RouteStop.Port("EEMUG"), // Muuga
    RouteStop.Port("FIKTK")  // Kotka
]);
Console.WriteLine($"{voyage.Legs.Count} legs, {voyage.DistanceNauticalMiles:F2} NM");
```

For a return trip from Lisbon to an exact GPS waypoint, repeat the departure port.

```csharp
var crossing = router.CalculateRoute([
    RouteStop.Port("PTLIS"),
    RouteStop.Coordinate(38.68090784903967, -9.201102605223568),
    RouteStop.Port("PTLIS")
]);
```

## Look up a port by code

`RouteStop.Port("AUSYD")` resolves the stored position offline. Pass it to
`CalculateRoute` alongside other ports or exact coordinate stops. Use two
uppercase ASCII letters followed by three uppercase letters or digits 2–9.
Malformed codes throw `ArgumentException`. A well-formed code missing from
the directory throws `KeyNotFoundException`.

The embedded [directory](Passage.Routing/Network/Data/Graph/port-coordinates.json)
contains 3,343 mappings, including the separate Maasvlakte entry added in
`20270101120000_AddMaasvlaktePort`. Values are
[longitude, latitude]`. Verify both sets of codes by piping a one-code-per-line
export of `SELECT "Unlocode" FROM "Ports"` to `python3 scripts/verify-port-codes.py`.
Rotterdam (NLRTM) uses the city-side Nieuwe Maas approach, Maasvlakte (NLMSV)
uses the Delta terminal basin, and Europoort (NLEUR) retains its own water point.
Singapore (SGSIN) and Keppel (SGKEP) have separate water positions.
`MaritimeRouteService.CreateAsync()` builds the in-memory index once during startup.
Calling `RouteStop.Port("AUSYD")` first builds the same index on demand.
The Liepaja entry uses the water endpoint from the indexed Liepaja–Ventspils route.
Salacgriva uses the [published marina position](https://www.eastbaltic.eu/salacgriva-port/).
These are port-level routing references.
The Helsinki entry uses the West Terminal 2 water position from
`20261227170000_AlignHelsinkiWestTerminal`. The [Port of Helsinki](https://www.portofhelsinki.fi/en/passengers/passenger-terminals/west-terminal-2/)
lists Tallinn services at this terminal. The older city position remains an
approach alias for saved requests. Refresh the snapshot manually when the source
directory changes. Curated approaches still match the resolved position.

## ASP.NET Core

```csharp
using Microsoft.Extensions.DependencyInjection;
using Passage.Routing;

builder.Services.AddPassageRouting();
```

Inject `IMaritimeRouteService` into controllers or endpoints. The host warms
the singleton before serving requests.

### Alternative route comparison

The router returns the first successful route by default. If that path fails
validation or has no path after network attachment, recovery can still search
for a bypass. To compare a successful route with an alternative around an
optional channel, enable comparison when constructing the service.

```csharp
var router = await MaritimeRouteService.CreateAsync(compareAlternativeRoutes: true);
```

For hosted applications use `builder.Services.AddPassageRouting(compareAlternativeRoutes: true)`.
A first route carrying a validation warning can be returned in default mode.
Comparison can replace it with a clear bypass. The comparison uses whatever
time remains in the 55-second window after the first calculation.
The setting forms part of `ValidationIdentity` for cached routes.

## Deployment and offline use

`dotnet publish` includes the index by default. If it is absent at startup,
the router checks the cache and downloads missing data when allowed.

| Setting | Effect |
| --- | --- |
| `PASSAGE_ROUTING_CACHE` | Choose a persistent cache directory. |
| `PASSAGE_GLOBAL_LAND_INDEX_PATH` | Use an existing verified SQLite file. |
| `PASSAGE_ROUTING_ALLOW_DOWNLOAD=false` | Require local data during build and startup. |
| `-p:PassageRoutingPublishIndex=false` | Omit the index from publish output. |
| `-p:PassageRoutingPrepare=false` | Skip build-time preparation and bundling. Initialize at startup. |

[MIT license](https://github.com/andriiosmak/passage-routing/blob/HEAD/LICENSE) for original code.
Shoreline © OpenStreetMap contributors, ODbL 1.0.
[Data sources and licenses](https://github.com/andriiosmak/passage-routing/blob/HEAD/Passage.Routing/Network/Data/THIRD-PARTY-NOTICES.md).

## Request persistence and execution

Persist ordered RouteStop requests with explicit Kind, Position and PortIdentifier.
Require Kind when reading stored JSON. Legacy GeoPoint JSON omits IsCoordinateEndpoint.
Invalidate old entries whose endpoint kind cannot be established. Include the engine, dataset,
shoreline identity, policy and geographic validation version in cache keys. Exclude uncertain results.
CalculateRoute runs synchronously. GetRouteAsync performs its work before returning a completed task
and can throw during the call. Bound CPU concurrency and queue capacity in the host.
Indexed startup requires Enabled mode. Off and Shadow use regional routing through standalone factories.

### Hosting and compatibility

Register AddPassageRouting during host configuration. Resolve the router after StartAsync
completes. Constructor-time resolution during startup throws InvalidOperationException.
The concrete service and IMaritimeRouteService share one instance per host. Use ValidationIdentity
with the full typed itinerary and options when caching. The legacy route includes schematic
directory references. Only the individual WaterPoints sequences describe calculated water legs.

## Reading route failures in GitHub Actions

The geography test for archived port controls has a 20-second watchdog on GitHub Actions and a 10-second watchdog locally. Ocean route tests use 20 seconds locally and 40 seconds on GitHub Actions. Both watchdogs apply only to the test harness.

If routing, geography or port regressions fail, the runner selects just the failed theory rows for one retry. The regression artifact retains both the original `<suite>.trx` and `<suite>.retry.trx`. Only a cancellation from the geography test's own watchdog can recover. A recovered case produces a warning. Geometry, clearance, validation status, route length and explicit performance failures still fail the build even when another attempt passes.
