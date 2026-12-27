#!/usr/bin/env bash
set -euo pipefail
feed="$1"
if [[ "$feed" != public ]]; then feed="$(cd "$feed" && pwd)"; fi
version="$2"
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
var builder = Host.CreateApplicationBuilder();
builder.Services.AddPassageRouting();
using var host = builder.Build();
await host.StartAsync();
var router = host.Services.GetRequiredService<IMaritimeRouteService>();
if (!ReferenceEquals(router, host.Services.GetRequiredService<MaritimeRouteService>())) throw new InvalidOperationException();
var route = router.CalculateRoute([RouteStop.Port("SESTO"), RouteStop.Port("EETLL")], default);
Console.WriteLine(route.Legs.Single().DistanceNauticalMiles);
if (!(route.Legs.Single().DistanceNauticalMiles > 0)) throw new InvalidDataException();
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
test -s "$work/out/data/open-sea/2026-12-22/land-index.sqlite"
test -s "$work/out/data/open-sea/2026-12-22/manifest.json"
export PASSAGE_ROUTING_CACHE="$work/empty"
unset PASSAGE_GLOBAL_LAND_INDEX_PATH
dotnet "$work/out/Consumer.dll"
