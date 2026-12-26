#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
directory=Passage.Routing/Network/Data/External/land-polygons-split-4326/2026-12-22
index="$directory/land-index.sqlite"
if [[ ! -f "$index" ]]; then
    curl --fail --location --retry 3 --output "$index.partial" https://github.com/andriiosmak/passage-routing/releases/download/data-2026.12.22/land-index.sqlite
    python3 scripts/shoreline.py verify "$index.partial"
    mv "$index.partial" "$index"
fi
python3 scripts/shoreline.py verify "$index"
dotnet test Passage.Routing.Tests -c Release --logger 'trx;LogFileName=full.trx'
python3 -c 'import xml.etree.ElementTree as ET; assert int(ET.parse("Passage.Routing.Tests/TestResults/full.trx").find(".//{*}Counters").get("passed")) >= 773'
