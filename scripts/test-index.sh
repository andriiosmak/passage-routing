#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
directory=$(python3 -c 'import sys; sys.path.insert(0, "scripts"); from shoreline import manifest; print(manifest.parent)')
version=${directory##*/}
index="$directory/land-index.sqlite"
download() {
    if [[ ! -f "$index" ]]; then
        curl --fail --location --retry 3 --output "$index.partial" "https://github.com/andriiosmak/passage-routing/releases/download/data-${version//-/.}/land-index.sqlite"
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
        bash scripts/preflight.sh release
        ;;
    download|verify) "$1" ;;
    *) echo "Expected download, verify or all" >&2; exit 2 ;;
esac
