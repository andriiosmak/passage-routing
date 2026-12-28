# Passage.Routing

Calculate approximate maritime routes and distances in nautical miles with .NET 10.
Includes a shipping network, port approaches and global shoreline checks.
For planning and reference only. Unsuitable for navigation.

## Install

```sh
dotnet add package Passage.Routing
```

The first build downloads the [1.47 GB shoreline index](https://github.com/andriiosmak/passage-routing/releases/tag/data-2026.12.22)
and verifies its SHA-256 checksum. Later builds reuse the same dataset under
`~/.passage/routing`. Restore alone installs the package. Routing works offline
once the data is available.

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

## ASP.NET Core

```csharp
using Passage.Routing;

builder.Services.AddPassageRouting();
```

Inject `IMaritimeRouteService` into controllers or endpoints. The host warms
the singleton before serving requests.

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

### Validation states and caching

A water leg reports IndexedClear when all required global shoreline checks have passed,
including any exact source-backed fairway links. RegionalOnly reports local checks under
Off or Shadow. ShorelineUnavailable, IncompleteCoverage, LandConflict and Warning require
attention and cannot be reused as an indexed route. Missing historical status is Unknown.
Treat a change to ValidationIdentity as a cache miss. Only the warning factory option permits
an indexed conflict to be returned by a strict service with the uncertainty flag. Missing
required coverage raises ValidationUncertain for indexed calls.
