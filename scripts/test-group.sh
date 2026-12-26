#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
project=Passage.Routing.Tests
# Unclassified engine cases join the route suite by default.
unit='FullyQualifiedName~.StrictGeographyTests.|FullyQualifiedName~.NetworkCorrectionTests.|FullyQualifiedName~.MaritimeRoutingAlgorithmTests.|FullyQualifiedName~.GeographicBoundaryTests.Longitude_unwrapping|FullyQualifiedName~.GeographicBoundaryTests.Route_requests'
data='FullyQualifiedName~.CountryApproachLoaderTests.|(FullyQualifiedName~.MaritimeNetworkTests.&FullyQualifiedName!~.MaritimeNetworkTests.Embedded_network)'
cache='FullyQualifiedName~.IndexTests.'
contracts='FullyQualifiedName~.PublicRoutingContractTests.'
excluded="$unit|FullyQualifiedName~.CountryApproachLoaderTests.|FullyQualifiedName~.MaritimeNetworkTests.|$cache|$contracts"
case "$1" in
    unit) filter="$unit" ;;
    data) filter="$data" ;;
    cache) filter="$cache" ;;
    contracts) filter="$contracts" ;;
    routes)
        others="$(echo "$excluded" | tr '|' '&' | sed 's/Name~/Name!~/g')"
        filter="($others)|FullyQualifiedName~.MaritimeNetworkTests.Embedded_network"
        ;;
    shoreline|ports)
        project=Passage.Routing/Tests/Passage.Routing.SelfTests.csproj
        if [[ "$1" == ports ]]; then filter=Category=PortRegression; else filter=Category!=PortRegression; fi ;;
    *) exit 2 ;;
esac
if [[ "${2:-}" == --list ]]; then
    dotnet test "$project" -c Release --no-build --list-tests --filter "$filter"
else
    dotnet test "$project" -c Release --no-build --filter "$filter" --logger "trx;LogFileName=$1.trx" --logger 'console;verbosity=normal'
fi
