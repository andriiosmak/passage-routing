# Maintaining Passage.Routing

## Curated port approach data

See [how to add a port or correct a route](Passage.Routing/Network/Data/CONTRIBUTING.md) for examples and verification steps.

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

## Release procedure

Run `dotnet pack Passage.Routing -c Release -o artifacts` and
`bash scripts/verify-package.sh artifacts 0.9.0` for a clean consumer.
Run `bash scripts/test-index.sh` with the pinned database at the path
beside the tracked manifest. A missing copy requires a published data asset.

For the initial dataset run `python3 scripts/shoreline.py stage PATH_TO_INDEX`
in a checkout with an empty artifacts destination. Attach the resulting
land-index.sqlite, manifest.json and SHA256SUMS to data-2026.12.22 after
approval. Include © OpenStreetMap contributors, ODbL 1.0, and links to
the source and transformation instructions. Verify anonymous access before
enabling cold downloads. Keep existing releases immutable.

For a refresh, edit scripts/request.json with the reviewed source hashes,
timestamp and semantic builder revision. Dispatch Prepare shoreline with
rebuild selected. Matching inputs skip all source transfers. For a new
candidate review the generated manifest and run the full tests against it.
Update the dated external manifest, version and paths in the reader, tests,
scripts and host together. Replace scripts/inputs.json with the approved
request. Preserve older assets for rollback.

## Publishing through GitHub Actions

Configure NuGet Trusted Publishing for andriiosmak/passage-routing,
publish.yml and the nuget environment. NUGET_USER defaults to aosmak.
Restrict version tag creation to trusted maintainers. After verifying the
data asset, push a reviewed tag such as `git push origin v0.9.0`.
Publishing a stable GitHub release with a new vMAJOR.MINOR.PATCH tag also triggers this workflow. Data tags and already published versions skip publication. A version tag starts regression tests and a clean package installation. The
publish job exchanges the GitHub identity for a temporary NuGet key.
A fresh runner installs the exact public version and calculates a route
before creating the GitHub release if needed. If verification needs another attempt,
rerun failed jobs to preserve the successful publication.

### Understanding Actions results

Each branch push runs one Passage.Routing CI workflow. It checks unit tests,
network data and cache behavior before shoreline geometry, routing contracts,
route regressions and 528 directional checks for 264 ports. The historical
DEKIE entry lacks a current directory record. Run one group locally with
`bash scripts/test-group.sh unit` or select `data`, `cache`, `contracts`,
`shoreline`, `routes` or `ports`. Use `bash scripts/test-index.sh` for all groups.

Every successful build verifies the package in a temporary .NET host.
Stable version tags also publish to NuGet and verify public installation.
Open the run
summary for failed route names, theory parameters, assertion messages and
stack traces. Download routing-regressions for the complete TRX report.

Build the two test projects once in Release mode before selecting individual
groups. Each group uses its own test host and reuses the built DLLs.
The routing fixture initializes the shared geography and prebuilt index once
per host before route deadlines begin. The cache, data and unit steps can run
without a shoreline installation. A failed group still allows the remaining
groups to report results. Any failure blocks packaging and publication.
