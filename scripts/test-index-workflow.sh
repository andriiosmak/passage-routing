#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
temp=$(mktemp -d)
trap 'rm -rf "$temp"' EXIT
mkdir -p "$temp/scripts" "$temp/Passage.Routing/Network/Data/External/model/2026-01-01"
cp scripts/{test-index.sh,preflight.sh} "$temp/scripts/"
cd "$temp"
directory=Passage.Routing/Network/Data/External/model/2026-01-01
index="$directory/land-index.sqlite"
cat > scripts/shoreline.py <<'FIXTURE'
import sys
from pathlib import Path
root = Path.cwd()
manifest = root / Path("Passage.Routing/Network/Data/External/model/2026-01-01/manifest.json")
if __name__ == "__main__":
    if sys.argv[1] != "verify" or Path(sys.argv[2]).read_bytes() != b"verified":
        raise SystemExit(1)
FIXTURE
unset SOL_INDEX_ROOT SOL_CANDIDATE
for attempt in plain candidate; do
    if [[ "$attempt" == candidate ]]; then export SOL_CANDIDATE=fixture; fi
    if bash scripts/preflight.sh release >error.log 2>&1; then exit 1; fi
    grep -q 'test-index.sh download.*test-index.sh verify' error.log
    if grep -q 'unbound variable' error.log; then exit 1; fi
done
printf corrupt > "$index.partial"
if bash scripts/test-index.sh verify; then exit 1; fi
test ! -e "$index"
printf verified > "$index.partial"
bash scripts/test-index.sh verify
test ! -e "$index.partial"
bash scripts/test-index.sh download
bash scripts/test-index.sh verify
printf broken > "$index"
if bash scripts/test-index.sh verify; then exit 1; fi
echo "Index fixture checks passed"
