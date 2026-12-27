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
dotnet test Passage.Routing.Tests -c Release --no-build "${args[@]}"
