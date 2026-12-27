#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
out=Passage.Routing.Tests/TestResults
mkdir -p "$out"
rm -f "$out/discovery.txt" "$out/failure-coverage.tsv" "$out/branch-evidence.tsv"
for suite in all unit exceptions contracts data infrastructure routing geography ports; do
    rm -f "$out/$suite.trx"
    if [[ $suite == all ]]; then
        python3 -c 'import time; print(time.time_ns())' > "$out/start.txt"
    fi
    bash scripts/test-group.sh "$suite" --list > "$out/$suite.txt"
done
cp "$out/all.txt" "$out/discovery.txt"
python3 scripts/check-plan.py
