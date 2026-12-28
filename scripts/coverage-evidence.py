"""Match Cobertura locations with reviewed evidence. A hit alone cannot approve a path."""
import csv
from collections import Counter
from hashlib import sha256
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

reports = Path(sys.argv[1])
output = Path("Passage.Routing.Tests/TestResults")
files = list(reports.rglob("coverage.cobertura.xml"))
plan = reports / "discovery.txt"
if plan.exists():
    files = [path for path in files if path.stat().st_mtime_ns >= plan.stat().st_mtime_ns]
if not files:
    sys.exit("Coverage attachment missing")
hits = Counter()
branches = {}
seen = set()
# A passing test name proves execution of that scenario, not a particular branch direction.
# Keep path qualification for relocated tests and separate same-named production sources.
for path in files:
    digest = sha256(path.read_bytes()).digest()
    if digest in seen:
        continue
    seen.add(digest)
    tree = ET.parse(path)
    for package in tree.findall(".//package"):
        if package.get("name") != "Passage.Routing":
            continue
        print("Routing branch coverage", package.get("branch-rate"), path.name)
        for definition in package.findall(".//class"):
            source = definition.get("filename").replace("\\", "/")
            file = "Passage.Routing/" + source.rsplit("Passage.Routing/", 1)[-1].removeprefix("./")
            for line in definition.findall("./lines/line"):
                key = file, int(line.get("number"))
                hits[key] += int(line.get("hits"))
                if line.get("branch") == "True":
                    branches.setdefault(key, set()).add(line.get("condition-coverage", "unknown"))

counts = Counter()
critical_missing = []
with (output / "failure-coverage.tsv").open() as stream, (output / "branch-evidence.tsv").open("w") as target:
    rows = csv.DictReader(stream, delimiter="\t")
    writer = csv.writer(target, delimiter="\t", lineterminator="\n")
    writer.writerow(["id", "location", "line hits", "conditions", "assertion", "status"])
    for row in rows:
        file, line = row["location"].rsplit(":", 1)
        key = file, int(line)
        result = "no sequence point" if key not in hits else "executed" if hits[key] else "unhit"
        counts[result] += 1
        writer.writerow([row["id"], row["location"], hits.get(key, ""), " | ".join(sorted(branches.get(key, set()))), row["scenario"], result])
        if row["execution"] == "passed" and result != "executed":
            if result == "unhit" and row["member"].endswith((".Complete", ".RequirePublishable", ".ReadPolygon", ".Refine", ".SelectPath", ".Register")):
                critical_missing.append(row["id"])
            print("Passing scenario lacks line execution", row["id"], row["location"], result)
if not hits:
    sys.exit("No routing-library coverage records")
print(dict(counts))
if critical_missing:
    sys.exit(f"Critical decision lines lack execution: {critical_missing}")
