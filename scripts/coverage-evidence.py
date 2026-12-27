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
            file = Path(definition.get("filename").replace("\\", "/")).name
            for line in definition.findall("./lines/line"):
                key = file, int(line.get("number"))
                hits[key] += int(line.get("hits"))
                if line.get("branch") == "True":
                    branches[key] = line.get("condition-coverage")

counts = Counter()
with (output / "failure-coverage.tsv").open() as stream, (output / "branch-evidence.tsv").open("w") as target:
    rows = csv.DictReader(stream, delimiter="\t")
    writer = csv.writer(target, delimiter="\t", lineterminator="\n")
    writer.writerow(["id", "location", "line hits", "conditions", "assertion", "status"])
    for row in rows:
        file, line = row["location"].rsplit(":", 1)
        key = Path(file).name, int(line)
        result = "no sequence point" if key not in hits else "executed" if hits[key] else "unhit"
        counts[result] += 1
        writer.writerow([row["id"], row["location"], hits.get(key, ""), branches.get(key, ""), row["scenario"], result])
if not hits:
    sys.exit("No routing-library coverage records")
print(dict(counts))
