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
dotnet test Passage.Routing.Tests --filter Category=Ports --logger "trx;LogFileName=ports.trx"
```

In Rider, run the PortRegressionTests class. To check one port from the terminal,
replace `Category=Ports` with `DisplayName~DEKEL` for Kiel, for example.
The runner records individual inbound and outbound results in
`Passage.Routing.Tests/TestResults/ports.trx` and returns a failing exit code for any failure.

The repository's `regression list.csv` names the reviewed primary ports. Historical DEKIE
is a visible skip. DEKEL covers Kiel. When moving the library, copy the list
to the parent of the library folder. Each row in Passage.Routing.Tests/port-controls.csv pairs two directory ports. The controls use archived named voyages from the December 22 country audit
and December 23 river repairs where available. The remaining pairs use a
nearby seed port at least 50 km away by approximate straight-line distance.
These additional pairs measure availability on new voyages. GBLGP uses its historical position because the seed omits it.
Keep the list and controls aligned when adding ports and update the expected
row count in Directions.

Each direction passes when the production service builds a positive finite
route with both endpoints preserved. A schematic port link can pass. The
check measures route availability. Shoreline and chart review are separate.
Each port regression calculation has a 50-second deadline after initialization.
The sampled voyage approach checks allow 20 seconds per direction after warm-up.

## Release procedure

Use a fresh package directory so the offline host consumes exactly the candidate.

```sh
out=$(mktemp -d)
version=$(dotnet msbuild Passage.Routing/Passage.Routing.csproj -nologo -getProperty:Version)
dotnet pack Passage.Routing -c Release -o "$out"
bash scripts/verify-package.sh "$out" "$version"
```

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
Limit release tags to trusted maintainers. Pull requests and branch pushes use
development versions. Tag pushes and manual checks on a version tag must satisfy
the same build and test jobs. A release event cannot initiate a second publish.
The protected NuGet environment authorizes package upload after the grouped
reports reconcile, failure paths are reviewed, the archive checksum is checked and
a clean consumer has run. A separate public installation check precedes creation
of the GitHub release. Keep failed or cancelled versions 0.9.4 and 0.9.5 retired.

### Running the release checks

Use the .NET 10 SDK, Python 3.9 or later, Git, Bash and the pinned shoreline. Provision a missing
index explicitly with `bash scripts/test-index.sh download` then
`bash scripts/test-index.sh verify`. Restore once with
`dotnet restore Passage.Routing.Tests`. The package smoke check uses the local NuGet
cache as a dependency feed. A missing dependency fails the offline check.

Run `bash scripts/preflight.sh release` to reproduce the separate workflow steps,
or `bash scripts/preflight.sh full` for one unfiltered execution.
`bash scripts/preflight.sh routes` builds a fresh candidate and runs fast checks and
routing regressions. Both complete gates check the reviewed inventory before local installation.
Run `bash scripts/test-group.sh exceptions` after a Release build to select exception
cases. Select a case with `dotnet test Passage.Routing.Tests -c Release --filter
"FullyQualifiedName~Rejects_null_code"`. Use `--filter Category=Contracts` to
include all contract tests, including their exception rows.

Each test has one Category and one Suite. Suite selects the workflow step.
Unit, Exceptions, Contracts, Data, Infrastructure, Routing, Geography and Ports
run independently. Every PR runs all groups, including uncertain changes.
Discovery must agree with both the reviewed file and the union of the groups.
Review additions and removals against the named cases in scripts/reviewed-tests.txt.
For reviewed port changes use `python3 scripts/port-catalogue.py --review`
and inspect the directional diff. The two endpoint roles keep their reviewed
coordinates where the current directory differs. Each reciprocal leg credits both
ports. TestResults contains discovery, TRX and failure reports.

### Local hook

Use `git config --show-origin --get core.hooksPath` and
`git rev-parse --git-path hooks/pre-push` first. If either identifies existing tooling
or Git LFS, retain it and integrate the gate in the existing hook manager.
For a repository without custom hooks, opt in from the permanent checkout
with `git config --local core.hooksPath .githooks`. Undo that setting with
`git config --local --unset core.hooksPath`. The hook tests the destination commit
from an archive. Branches and tags both run the full release preflight once per distinct commit. Run
`bash scripts/test-pre-push.sh` to simulate mixed refs locally.
If the connection closes during testing, repeat the identical push within 15 minutes
of completion. The hook can reuse the successful check once for the same remote,
destinations, outgoing objects and previous remote tips.

To inspect branch evidence after a release build, run
`dotnet test Passage.Routing.Tests -c Release --no-build --filter Suite=Exceptions --collect "XPlat Code Coverage"`.
Then run `python3 scripts/failure-paths.py` and
`python3 scripts/coverage-evidence.py Passage.Routing.Tests/TestResults`.
Review the reported source conditions and assertions before approving an inventory change.
The source scan intentionally stops publication on an unreviewed path.
A source-line hit cannot prove a particular catch filter, reason, row or token.

The hook writes logs below the Git directory in pre-push-reports. Use the
commit shown in the log for reproduction. Leave the hook disabled until the
reviewed gate has passed. Existing custom hooks must retain their current
commands. When chaining two checks, capture pre-push stdin once and replay it
to each hook. Check Git LFS configuration before changing hooksPath.

## Complete an interrupted package release

For a version that has reached NuGet, choose the reviewed version tag in Passage.Routing CI
and set recovery_run to the original tag push run ID. The protected recovery job verifies the
source commit, retained archive checksum, registry signatures and package payload before the
public consumer run. It can complete a missing release. Retired versions remain blocked.
Missing evidence or divergent content requires manual investigation. Keep the retained
package and checksum together until the release is complete.

## Shoreline and historical controls

Keep scripts/inputs.json as the active data and scripts/request.json as the proposed update.
Equal content selects reuse. Review changed inputs, stage the candidate and promote only after
independent inventory, version and geometry checks. The regression list preserves historical
membership. Passage.Routing.Tests/port-controls.csv specifies executable pins and directions.
DEKIE has its own Kiel test. See scripts/port-catalogue.py for reverse-direction credit.

Run bash scripts/test-index.sh download followed by bash scripts/test-index.sh verify on a fresh
checkout. The default script invocation runs release verification. Use the canonical
Passage.Routing/Tools/build-global-land-index.py for reviewed updates. Retain the Tools wrapper
and the external audit assembly compatibility grant until the owners confirm retirement.
