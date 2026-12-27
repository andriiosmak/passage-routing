#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
case "${1:-}" in
    routes|release|full) ;;
    *) echo "Usage: bash scripts/preflight.sh routes|release|full" >&2; exit 2 ;;
esac
trap 'echo "Failed $1 at line $LINENO. Reproduce with bash scripts/preflight.sh $1. See Passage.Routing.Tests/TestResults." >&2' ERR
index=Passage.Routing/Network/Data/External/land-polygons-split-4326/2026-12-22/land-index.sqlite
if [[ ! -f "$index" && -n ${SOL_INDEX_ROOT:-} ]]; then
    mkdir -p "$(dirname "$index")"
    cp "$SOL_INDEX_ROOT/$index" "$index"
fi
if [[ ! -f "$index" ]]; then
    echo "Run bash scripts/test-index.sh download then echo "Starting $1 at $(date -u +%FT%TZ) in $PWD"
if [[ -n ${SOL_CANDIDATE:-} ]]; then
    echo "Candidate $SOL_CANDIDATE"
elif git rev-parse --verify HEAD >/dev/null 2>&1; then
    git rev-parse HEAD
    git status --porcelain
fi
bash scripts/test-index.sh verify" >&2
    exit 1
fi
echo "Starting $1 at $(date -u +%FT%TZ) in $PWD"
if [[ -n ${SOL_CANDIDATE:-} ]]; then
    echo "Candidate $SOL_CANDIDATE"
elif git rev-parse --verify HEAD >/dev/null 2>&1; then
    git rev-parse HEAD
    git status --porcelain
fi
bash scripts/test-index.sh verify
python3 Passage.Routing/Network/Data/verify-assets.py
python3 scripts/port-catalogue.py
python3 scripts/test-reconciliation.py
bash scripts/test-pre-push.sh
unset PASSAGE_GLOBAL_LAND_INDEX_PATH
# Offline creation passes allowDownload=false. The retry tests inject their own in-memory transfer.
# The package smoke host independently disables all transfers during consumption.
unset PASSAGE_ROUTING_ALLOW_DOWNLOAD
mkdir -p artifacts
SOL_OUTPUT=$(mktemp -d "$PWD/artifacts/preflight.XXXXXXXX")
export SOL_OUTPUT
trap 'echo "Elapsed ${SECONDS}s for $1"; rm -rf "$SOL_OUTPUT"' EXIT
dotnet build Passage.Routing.Tests -c Release --artifacts-path "$SOL_OUTPUT" -p:NuGetAudit=false
bash scripts/discover.sh
python3 scripts/test-evidence.py
if [[ $1 == routes ]]; then
    for group in unit exceptions contracts data infrastructure routing geography; do
        bash scripts/test-group.sh "$group"
    done
    python3 scripts/test-report.py --routes
    exit 0
fi
if [[ $1 == full ]]; then
    failed=0
    bash scripts/test-group.sh all || failed=1
    python3 scripts/test-report.py --all || failed=1
    [[ $failed == 0 ]] || exit 1
    python3 scripts/port-catalogue.py Passage.Routing.Tests/TestResults/all.trx
else
    failed=0
    for group in unit exceptions contracts data infrastructure routing geography ports; do
        bash scripts/test-group.sh "$group" || failed=1
    done
    python3 scripts/test-report.py --check
    python3 scripts/port-catalogue.py Passage.Routing.Tests/TestResults/ports.trx
    [[ $failed == 0 ]] || exit 1
fi
version=$(dotnet msbuild Passage.Routing/Passage.Routing.csproj -getProperty:Version)
# The package includes the preparation utility from its conventional Release path.
# Copy the exact tool built for this run instead of accepting an old bin directory.
prepare=Tools/Passage.Routing.Prepare/bin/Release/net10.0
mkdir -p "$prepare"
cp "$SOL_OUTPUT/bin/Passage.Routing.Prepare/release/Passage.Routing.Prepare.dll" "$prepare/"
cp "$SOL_OUTPUT/bin/Passage.Routing.Prepare/release/Passage.Routing.Prepare.runtimeconfig.json" "$prepare/"
dotnet pack Passage.Routing -c Release --artifacts-path "$SOL_OUTPUT" --no-build -o "$SOL_OUTPUT/feed"
PASSAGE_GLOBAL_LAND_INDEX_PATH="$PWD/$index" bash scripts/verify-package.sh "$SOL_OUTPUT/feed" "$version"
status=0
python3 scripts/failure-paths.py "$1" || status=1
if [[ $1 == release ]]; then python3 scripts/coverage-evidence.py Passage.Routing.Tests/TestResults; fi
[[ $status == 0 ]] || exit 1
echo "Passed $1 in ${SECONDS}s"
