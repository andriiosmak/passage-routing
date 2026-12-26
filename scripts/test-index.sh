#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
directory=Passage.Routing/Network/Data/External/land-polygons-split-4326/2026-12-22
index="$directory/land-index.sqlite"
download() {
    if [[ ! -f "$index" ]]; then
        curl --fail --location --retry 3 --output "$index.partial" https://github.com/andriiosmak/passage-routing/releases/download/data-2026.12.22/land-index.sqlite
    fi
}

verify() {
    if [[ ! -f "$index" ]]; then
        python3 scripts/shoreline.py verify "$index.partial"
        mv "$index.partial" "$index"
    else
        python3 scripts/shoreline.py verify "$index"
    fi
}

case "${1:-all}" in
    all)
        download
        verify
        dotnet build Passage.Routing.Tests -c Release
        dotnet build Passage.Routing/Tests/Passage.Routing.SelfTests.csproj -c Release
        for group in unit data cache contracts shoreline routes ports; do
            bash scripts/test-group.sh "$group"
        done
        python3 scripts/test-report.py --check
        ;;
    download|verify) "$1" ;;
    *) echo "Expected download, verify or all" >&2; exit 2 ;;
esac
