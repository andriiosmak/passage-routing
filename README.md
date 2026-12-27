# Passage.Routing

Calculate approximate maritime routes and distances in nautical miles with .NET 10.
Includes a shipping network, port approaches and global shoreline checks.
For planning and reference only. Unsuitable for navigation.

## Install

```sh
dotnet add package Passage.Routing --version 0.9.4
```

The first build downloads the [1.47 GB shoreline index](https://github.com/andriiosmak/passage-routing/releases/tag/data-2026.12.22)
and verifies its SHA-256 checksum. Later builds reuse the same dataset under
`~/.passage/routing`. Restore alone installs the package. Routing works offline
once the data is available.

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
    Console.WriteLine($"{leg.DistanceNauticalMiles:F1} nautical miles");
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
