#!/usr/bin/env bash
set -euo pipefail
feed="$(cd "$1" && pwd)"
version="$2"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"
export NUGET_PACKAGES="$work/packages"
dotnet new console --framework net10.0 --no-restore
dotnet add package Passage.Routing --version "[$version]" --no-restore
dotnet restore --source "$feed" --source https://api.nuget.org/v3/index.json -p:NuGetAudit=false
cmp "$feed/Passage.Routing.$version.nupkg" "packages/passage.routing/$version/passage.routing.$version.nupkg"
cat > Program.cs <<'CS'
using Passage.Routing;
using Passage.Routing.Contracts;
var router = MaritimeRouteService.CreateDefault();
var route = router.CalculateRoute([RouteStop.Port(59.333333,18.05), RouteStop.Port(59.450128,24.766676)], default);
Console.WriteLine(route.Legs.Single().DistanceNauticalMiles);
if (!(route.Legs.Single().DistanceNauticalMiles > 0)) throw new InvalidDataException();
CS
dotnet run --no-restore
