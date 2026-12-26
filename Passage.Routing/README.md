# Passage.Routing

Offline, approximate maritime routing with bundled shipping network, port
approaches and coastline data. The results are reference routes and distances,
unsuitable for navigation.

```csharp
using Passage.Routing;
using Passage.Routing.Contracts;

var router = MaritimeRouteService.CreateDefault();
var route = router.CalculateRoute([
    RouteStop.Port(59.333333, 18.05),
    RouteStop.Port(59.450128, 24.766676)
], cancellationToken);

foreach (var leg in route.Legs)
{
    // Water geometry excludes schematic directory links.
    var points = leg.WaterPoints;
}
```

Choose `Coordinate` for an exact location and `Port` for an approximate directory
reference that may require a water anchor. Each leg has its own requested stops
and resolved water start/end (first and last points). Legs are calculated and
validated independently, so an intermediate port can have different water
anchors; do not introduce an unchecked connection between legs. Longitude
may be unwrapped beyond ±180 within each leg. Long direct coordinate legs
include intermediate points along the checked longitude/latitude line so that the
summed spherical segment distances approximate its length. Distance excludes reference links.

An optional port identifier selects a specific curated approach independently
of the supplied directory coordinate. Supported identifiers are
`SESTO-STADSGARDEN`, `NZAKL-RANGITOTO`, `CNNJG-YANGTZE` and
`CNNTG-YANGTZE`. The identifier takes precedence and the original requested
position remains in the result. Unknown identifiers are rejected.

Calculation is synchronous, CPU-intensive and cancellable. Hosts choose their
own execution scheduling. Expected route failures use
`MaritimeRouteUnavailableException`; malformed inputs and cancellation use
standard .NET exceptions. The compatibility `GetRouteAsync` API retains the
existing schematic markers and multi-stop behavior for Passage persistence.

See [data provenance and limitations](Network/Data/README.md) and
[third-party notices](Network/Data/THIRD-PARTY-NOTICES.md).

`RoutingData.Version` identifies the bundled asset manifest. Calculated routes
include that version. The geographic clearance algorithm has a separate
`MaritimeGeography.ValidationVersion` compatibility identifier.

For route provenance, record both `CalculatedRoute.DatasetVersion` (the
embedded asset manifest hash) and `CalculatedRoute.EngineVersion` (the
compiled assembly module identifier).
The engine identifier is build-specific. `MaritimeGeography.ValidationVersion`
identifies the strict clearance policy and is available at runtime.

## Curated port approach data

See [how to add a port or correct a route](Network/Data/CONTRIBUTING.md) for examples and verification steps.

The catalogue loads embedded `Approaches/Data/<country>.json` files using lowercase
ISO 3166-1 alpha-2 country or territory codes. Coordinates are `[longitude, latitude]`.
Each port has a name, one or more exact directory aliases, and either a guide,
a reference to a shared waterway, or an additional waypoint. Optional metadata
specifies a terminal identifier, network gateway and ordered river corridor.
Shared waterways define a common ordered line once, with each associated port
selecting its anchor by index. Country files use the same validation and lookup.

The resource manifest includes these files. Update their manifest hashes when
changing approach data and run the routing regression tests before pushing.

### Network and coastline corrections

`Network/Data/Graph/network-corrections.json` describes ordered graph repairs, with
operations for replacing a segment or passage, moving a junction, removing a
line and adding a connection. Existing passage exclusions are declared in the
same network data. Corrections match the pinned source and preserve
segment endpoints. `Network/Data/Geography/geographic-layers.json` describes geographic
resource roles, base-land replacement windows, harbour structures, and canal
and river corridor widths. The routing algorithms apply these definitions
without country- or port-dependent branches.

The strict geography consumes the base land, regional land and structure layers.
Port routing additionally uses mapped water, port-only land and canal corridors.
Preserve layer order and the distinction between these policies when updating
regional data.

## Extraction and package verification

The library and its tests have no project dependencies outside these two
directories. Keep the data generation tools under
`Tools/maritime-routing-data`, the library audit under
`Tools/Passage.Routing.Audit` and benchmarks under
`Tools/Passage.Routing.Benchmarks` with the new repository. The older
`Tools/RouteAudit` is a Passage compatibility command that delegates to the
library-owned audit. The standalone command is
`dotnet run --project Tools/Passage.Routing.Audit -- port-fixture FIXTURE OUTPUT [UNLOCODE ...]`.

From the current PassageAPI repository:

```sh
python3 Passage.Routing/Network/Data/verify-assets.py
dotnet test Passage.Routing.Tests -c Release
bash scripts/check-routing-package.sh
```

The package check creates a unique local NuGet package and tests PassageApi
against it. Normal builds continue to use the project reference. The package
contains the existing source notices and licenses for the embedded assets.
Before publishing a public package, confirm the library source license and
the redistribution obligations for all bundled datasets and generation
sources; local package construction does not establish legal clearance.

## Run the port regression list

From the repository root, run the following command with the .NET 10 SDK.

```sh
dotnet test Passage.Routing/Tests --filter Category=PortRegression --logger "trx;LogFileName=ports.trx"
```

In Rider, run the PortRegressionTests class. To check one port from the terminal,
replace `Category=PortRegression` with `DisplayName~DEKEL` for Kiel, for example.
The runner records individual inbound and outbound results in
`Passage.Routing/Tests/TestResults/ports.trx` and returns a failing exit code for any failure.

The repository's `regression list.csv` selects 264 current ports. Historical DEKIE
is a visible skip. DEKEL covers Kiel. When moving the library, copy the list
to the parent of the library folder. Each row in Tests/port-controls.csv pairs two directory ports. The controls use archived named voyages from the December 22 country audit
and December 23 river repairs where available. The remaining pairs use a
nearby seed port at least 50 km away by approximate straight-line distance.
These additional pairs measure availability on new voyages. GBLGP uses its historical position because the seed omits it.
Keep the list and controls aligned when adding ports and update the expected
row count in Directions.

Each direction passes when the production service builds a positive finite
route with both endpoints preserved. A schematic port link can pass. The
check measures route availability. Shoreline and chart review are separate.
Each calculation has a 25-second cancellation deadline after initialization.

## Indexed routing on .NET 10

Install with `dotnet add package Passage.Routing --version 0.8.0`.
The example above uses the bundled data. For global clearance use
`await MaritimeRouteService.CreateIndexedDefaultAsync(cacheDirectory)`
once at startup. The first download requires the public
[data-2026.12.22 asset](https://github.com/andriiosmak/passage-routing/releases/tag/data-2026.12.22).
Until that asset is available, set PASSAGE_GLOBAL_LAND_INDEX_PATH to
the matching prebuilt land-index.sqlite before startup. For offline use
pass allowDownload: false. Keep the cache on a persistent writable volume.
The December 22 dataset occupies 1,470,140,416 bytes on disk.

MIT applies to original code. See Network/Data/THIRD-PARTY-NOTICES.md
inside the package for separate data terms and attribution, including
© OpenStreetMap contributors under ODbL 1.0.
