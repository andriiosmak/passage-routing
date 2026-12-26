#!/usr/bin/env bash
set -euo pipefail
feed="$1"
if [[ "$feed" != public ]]; then feed="$(cd "$feed" && pwd)"; fi
version="$2"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir "$work/app"
cd "$work/app"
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
    dotnet restore --source "$feed" --source https://api.nuget.org/v3/index.json -p:NuGetAudit=false
    cmp "$feed/Passage.Routing.$version.nupkg" "$work/packages/passage.routing/$version/passage.routing.$version.nupkg"
fi
cat > Program.cs <<'CS'
using Passage.Routing;
using Passage.Routing.Contracts;
var builder = Host.CreateApplicationBuilder();
builder.Services.AddPassageRouting();
using var host = builder.Build();
await host.StartAsync();
var router = host.Services.GetRequiredService<IMaritimeRouteService>();
if (!ReferenceEquals(router, host.Services.GetRequiredService<MaritimeRouteService>())) throw new InvalidOperationException();
var route = router.CalculateRoute([RouteStop.Port(59.333333,18.05), RouteStop.Port(59.450128,24.766676)], default);
Console.WriteLine(route.Legs.Single().DistanceNauticalMiles);
if (!(route.Legs.Single().DistanceNauticalMiles > 0)) throw new InvalidDataException();
await host.StopAsync();
CS
export PASSAGE_ROUTING_CACHE="$work/cache"
unset PASSAGE_GLOBAL_LAND_INDEX_PATH PASSAGE_ROUTING_ALLOW_DOWNLOAD
dotnet build -c Release --no-restore
export PASSAGE_ROUTING_ALLOW_DOWNLOAD=false
dotnet publish -c Release --no-restore -o "$work/out"
test -s "$work/out/data/open-sea/2026-12-22/land-index.sqlite"
test -s "$work/out/data/open-sea/2026-12-22/manifest.json"
export PASSAGE_ROUTING_CACHE="$work/empty"
dotnet "$work/out/Consumer.dll"
