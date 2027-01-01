#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
case "$1" in
    exceptions) filter='Suite=Exceptions' ;;
    unit|contracts|data|infrastructure|routing|geography|ports)
        filter="Suite=$(echo "$1" | awk '{print toupper(substr($0,1,1)) substr($0,2)}')" ;;
    routes) filter='Category=Routing|Category=Contracts|Category=Geography' ;;
    all) filter='' ;;
    *) exit 2 ;;
esac
args=()
if [[ -n $filter ]]; then args+=(--filter "$filter"); fi
if [[ ${2:-} == --list ]]; then
    args+=(--list-tests)
else
    if [[ $1 == exceptions ]]; then
        args+=(--collect "XPlat Code Coverage")
    fi
    args+=(--logger "trx;LogFileName=$1.trx" --logger 'console;verbosity=normal')
fi
if [[ -n ${SOL_OUTPUT:-} ]]; then
    args+=(--artifacts-path "$SOL_OUTPUT" --results-directory "$PWD/Passage.Routing.Tests/TestResults")
fi
if [[ $1 == ports && ${2:-} != --list ]]; then
    export PASSAGE_ROUTING_ALLOW_DOWNLOAD=false
    if [[ -z ${PASSAGE_GLOBAL_LAND_INDEX_PATH:-} ]]; then
        PASSAGE_GLOBAL_LAND_INDEX_PATH=$(python3 -c 'import sys; sys.path.insert(0, "scripts"); from shoreline import manifest; print(manifest.parent / "land-index.sqlite")')
        export PASSAGE_GLOBAL_LAND_INDEX_PATH
    fi
fi
report="Passage.Routing.Tests/TestResults/$1.trx"
if [[ ${GITHUB_ACTIONS:-} == true && ${2:-} != --list ]]; then
    rm -f "$report" "${report%.trx}.retry.trx"
fi
dotnet test Passage.Routing.Tests -c Release --no-build "${args[@]}" || {
    status=$?
    if [[ ${GITHUB_ACTIONS:-} == true && -f $report && ${2:-} != --list ]]; then
        case "$1" in
            routing|geography|ports)
                if python3 scripts/retry-routes.py "$report"; then
                    exit 0
                fi
                ;;
        esac
        python3 scripts/test-report.py --annotate-failures "$report" || echo "Could not read $report" >&2
    fi
    exit "$status"
}
