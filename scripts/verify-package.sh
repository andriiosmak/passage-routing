#!/usr/bin/env bash
set -euo pipefail
feed="$1"
if [[ "$feed" != public ]]; then feed="$(cd "$feed" && pwd)"; fi
version="$2"
release_date=$(python3 -c 'import sys; from pathlib import Path; sys.path.insert(0, str(Path(sys.argv[1]).resolve().parent)); from shoreline import manifest; print(manifest.parent.name)' "$0")
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir "$work/app"
cd "$work/app"
dependencies=${NUGET_PACKAGES:-$HOME/.nuget/packages}
export NUGET_PACKAGES="$work/packages"
dotnet new web --name Consumer --output . --framework net10.0 --no-restore
dotnet add package Passage.Routing --version "[$version]" --no-restore
if [[ "$feed" == public ]]; then
    url="https://api.nuget.org/v3-flatcontainer/passage.routing/$version/passage.routing.$version.nupkg"
    for attempt in {1..60}; do
        if curl -fsSI "$url" > /dev/null; then break; fi
        sleep 20
    done
    dotnet restore --no-http-cache --source https://api.nuget.org/v3/index.json
else
    dotnet restore --source "$feed" --source "$dependencies" -p:NuGetAudit=false
    python3 - "$feed/Passage.Routing.$version.nupkg" <<'PYZIP'
import sys
import zipfile
with zipfile.ZipFile(sys.argv[1]) as package:
    readme = package.read("README.md").decode("utf-8")
    for required in ("dotnet add package Passage.Routing", "RouteStop.Port(", "CalculateRoute("):
        if required not in readme:
            raise SystemExit(f"Missing installed example {required}")
    if "dotnet add package Passage.Routing --version" in readme:
        raise SystemExit("Consumer instructions must use the active stable package")
    for tool in ("Passage.Routing.Prepare.dll", "Passage.Routing.Prepare.runtimeconfig.json", "manifest.json"):
        if not package.read("tools/" + tool):
            raise SystemExit(f"Empty package tool resource {tool}")
    for filename in package.namelist():
        lower = filename.lower()
        if any(part in lower for part in ("xunit", "coverlet", "testhost", "scripts/reviewed", "fixtures/", "testresults/", ".tests.", "port-controls.csv")):
            raise SystemExit(f"Test material found in package: {filename}")
        if lower.endswith(".nuspec"):
            manifest = package.read(filename).lower()
            if any(item in manifest for item in (b"xunit", b"coverlet", b"microsoft.net.test.sdk")):
                raise SystemExit("Test dependency in consumer package")
PYZIP
    cmp "$feed/Passage.Routing.$version.nupkg" "$work/packages/passage.routing/$version/passage.routing.$version.nupkg"
fi
cat > Program.cs <<'CS'
using Passage.Routing;
using Passage.Routing.Contracts;
if (RouteStop.Port("AUSYD") != RouteStop.Port(-33.854167, 151.2)) throw new InvalidDataException();
try
{
    RouteStop.Port("ausyd");
    throw new InvalidOperationException("Malformed port was accepted");
}
catch (ArgumentException error) when (error.ParamName == "portCode") { }
Console.WriteLine("Consumer directory checked. Creating the offline host.");
using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(3));
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    ContentRootPath = AppContext.BaseDirectory,
    DisableDefaults = true
});
builder.Services.AddPassageRouting();
using var host = builder.Build();
Console.WriteLine("Starting published consumer with network transfers disabled.");
await host.StartAsync(budget.Token);
Console.WriteLine("Indexed startup verified.");
var router = host.Services.GetRequiredService<IMaritimeRouteService>();
if (!ReferenceEquals(router, host.Services.GetRequiredService<MaritimeRouteService>())) throw new InvalidOperationException();
var route = router.CalculateRoute([RouteStop.Port("SESTO"), RouteStop.Port("EETLL")], budget.Token);
Console.WriteLine(route.Legs.Single().DistanceNauticalMiles);
var leg = route.Legs.Single();
if (!(leg.DistanceNauticalMiles > 0) || leg.ValidationUncertain ||
    leg.ValidationStatus != RouteValidationStatus.IndexedClear ||
    leg.Departure != RouteStop.Port("SESTO") || leg.Arrival != RouteStop.Port("EETLL"))
    throw new InvalidDataException("Installed router failed the indexed contract.");
await host.StopAsync();
CS
export PASSAGE_ROUTING_CACHE="$work/cache"
if [[ "$feed" == public ]]; then
    unset PASSAGE_GLOBAL_LAND_INDEX_PATH PASSAGE_ROUTING_ALLOW_DOWNLOAD
else
    export PASSAGE_ROUTING_ALLOW_DOWNLOAD=false
fi
dotnet build -c Release --no-restore
export PASSAGE_ROUTING_ALLOW_DOWNLOAD=false
dotnet publish -c Release --no-restore -o "$work/out"
test -s "$work/out/data/open-sea/$release_date/land-index.sqlite"
test -s "$work/out/data/open-sea/$release_date/manifest.json"
export PASSAGE_ROUTING_CACHE="$work/empty"
unset PASSAGE_GLOBAL_LAND_INDEX_PATH
python3 - "$work/out/Consumer.dll" <<'PYRUN'
import subprocess
import sys
try:
    subprocess.run(["dotnet", sys.argv[1]], timeout=240, check=True)
except subprocess.TimeoutExpired:
    sys.exit("Consumer did not complete within 240 seconds")
PYRUN
