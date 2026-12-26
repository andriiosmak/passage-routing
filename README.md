# Passage.Routing

Approximate offline maritime routing for .NET 10. Unsuitable for navigation.
See [usage and data sources](Passage.Routing/README.md). MIT covers original code.
[Third-party notices](Passage.Routing/Network/Data/THIRD-PARTY-NOTICES.md) apply to adapted code and datasets.

Install Passage.Routing 0.8.0 from a local feed during development.
For strict global clearance, initialize before serving requests.

```csharp
var router = await Passage.Routing.MaritimeRouteService.CreateIndexedDefaultAsync("/var/cache/passage");
```

The first online initialization requires the data-2026.12.22 release asset
land-index.sqlite (1,470,140,416 bytes). Until that asset is published,
set PASSAGE_GLOBAL_LAND_INDEX_PATH to the verified local database.
Use allowDownload: false for offline startup. Mount a persistent writable cache
across container replacements. The cache key includes the database digest.
Use one dataset per process. The synchronous factories perform local lookups only.

The shoreline is derived from © OpenStreetMap contributors under ODbL 1.0.
See [source and transformation details](Passage.Routing/Network/Data/README.md).
Reuse the existing database for code releases. Only run the builder manually
when the pinned source or generation logic changes.

## Release procedure

Run `dotnet pack Passage.Routing -c Release -o artifacts` and
`bash scripts/verify-package.sh artifacts 0.8.0` for a clean consumer.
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
data asset, push a reviewed tag such as `git push origin v0.8.0`.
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

Every successful build verifies the package in a temporary console app.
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
