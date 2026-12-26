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

regression() {
    dotnet test Passage.Routing.Tests -c Release --logger 'trx;LogFileName=full.trx' --logger 'console;verbosity=normal'
}

counts() {
    python3 -c 'import xml.etree.ElementTree as ET; assert int(ET.parse("Passage.Routing.Tests/TestResults/full.trx").find(".//{*}Counters").get("passed")) >= 773'
}

case "${1:-all}" in
    all) download; verify; regression; counts ;;
    download|verify|regression|counts) "$1" ;;
    *) echo "Expected download, verify, regression, counts or all" >&2; exit 2 ;;
esac
