#!/usr/bin/env bash
set -euo pipefail
feed="$1"
if [[ "$feed" != public ]]; then feed="$(cd "$feed" && pwd)"; fi
version="$2"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"
export NUGET_PACKAGES="$work/packages"
dotnet new console --framework net10.0 --no-restore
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
    cmp "$feed/Passage.Routing.$version.nupkg" "packages/passage.routing/$version/passage.routing.$version.nupkg"
fi
cat > Program.cs <<'CS'
using Passage.Routing;
using Passage.Routing.Contracts;
var router = MaritimeRouteService.CreateDefault();
var route = router.CalculateRoute([RouteStop.Port(59.333333,18.05), RouteStop.Port(59.450128,24.766676)], default);
Console.WriteLine(route.Legs.Single().DistanceNauticalMiles);
if (!(route.Legs.Single().DistanceNauticalMiles > 0)) throw new InvalidDataException();
CS
dotnet run --no-restore
