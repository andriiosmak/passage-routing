"""Build traceable migration and coverage reports directly from the candidate."""
from pathlib import Path
import csv
import runpy
from collections import defaultdict, Counter
import hashlib
import json
import re
import sys

root = Path("Passage.Routing.Tests")
out = root / "TestResults"
out.mkdir(exist_ok=True)
verify = runpy.run_path(str(Path(__file__).with_name("test-report.py")))
test_names = Path("scripts/reviewed-tests.txt").read_text().splitlines()
units = {}
for folder in sorted(root.iterdir()):
    if not folder.is_dir() or folder.name in ("obj", "bin", "TestResults"):
        continue
    for f in folder.rglob("*.cs"):
        for cls in re.findall(r"public (?:sealed )?class (\w+Tests)\b", f.read_text()):
            if cls in units:
                raise SystemExit(f"Ambiguous test class {cls} in {units[cls]} and {f}")
            units[cls] = f

with (out / "migration.tsv").open("w") as f:
    writer = csv.writer(f, delimiter="\t", lineterminator="\n")
    writer.writerow(["reviewed case", "source", "previous location", "category", "execution suite"])
    execution = {}
    for suite in verify["groups"]:
        for case in verify["discovered"](out / f"{suite}.txt"):
            if case in execution:
                raise ValueError(f"Duplicate execution assignment for {case}: {execution[case]} and {suite}")
            execution[case] = suite
    reviewed = set(test_names)
    missing = reviewed - execution.keys()
    extra = execution.keys() - reviewed
    if missing or extra:
        raise ValueError(f"Migration mismatch: missing {sorted(missing)[:5]}, unexpected {sorted(extra)[:5]}")
    for case in test_names:
        cls = case.split(".")[3]
        path = units[cls]
        previous = ("Passage.Routing/Tests/" if cls in ("PortRegressionTests", "GlobalLandReferenceTests")
                    else "Passage.Routing.Tests/") + path.name
        if cls in {
            "FailureBoundaryTests", "ExceptionContractTests", "TestCatalogueTests",
            "NavigationFailureTests", "RepairFailureTests", "ShorelineFaultTests",
        }:
            previous = "New case"
        if cls in {"PortDirectoryTests", "GulfCrossingTests"}:
            previous = "Concurrent checkout and boundary additions"
        writer.writerow([case, path, previous, path.parent.name, execution[case]])

usage = {}
for file in sorted((root / "Fixtures").rglob("*")):
    if not file.is_file():
        continue
    readers = [str(code) for code in root.rglob("*.cs") if file.name + '"' in code.read_text()]
    if file.name.endswith("-review-coastline.geojson"):
        readers += [str(code) for code in root.rglob("*.cs") if "{portName}-review-coastline.geojson" in code.read_text()]
    usage[file.name] = dict(sha256=hashlib.sha256(file.read_bytes()).hexdigest(), readers=readers)
(out / "fixture-consumers.json").write_text(json.dumps(usage, indent=2) + "\n")
print(len(units), "classes,", len(test_names), "scenario rows,", len(usage), "resources")

# Preserve the role of the historical controls, including aliases and nearby GPS pins.
catalogue = json.loads(Path("scripts/reviewed-ports.json").read_text())
places = {tuple(row["start"][1:]): row["start"][0] for row in catalogue["cases"]}
historical = defaultdict(list)
for path in sorted((root / "Fixtures").glob("*.json")):
    fixture = json.loads(path.read_text())
    if not isinstance(fixture, dict):
        continue
    for record in fixture.get("ports", []):
        code = record["unlocode"]
        position = (record["latitude"], record["longitude"])
        historical[code].append((path.name, position, places.get(position) == code))
with (out / "historical-controls.tsv").open("w") as handle:
    writer = csv.writer(handle, delimiter="\t", lineterminator="\n")
    writer.writerow(["primary", "source", "latitude", "longitude", "exact coordinate match"])
    for key, values in sorted(historical.items()):
        for source, point, equal in values:
            writer.writerow([key, source, *point, equal])

# Compare the four regional theories only inside the same endpoint contract.
regional = defaultdict(list)
for unit in units.values():
    text = unit.read_text()
    if "Harbour_connections_reach_checked_water_in_both_directions" not in text:
        continue
    for line in text.splitlines():
        if "[InlineData(" not in line:
            continue
        fields = line.split("[InlineData(")[1].split(")")[0].split(",")
        if len(fields) != 4:
            continue
        try:
            lat, lon, other_lat, other_lon = map(float, fields)
        except ValueError:
            continue
        a, b = (lat, lon), (other_lat, other_lon)
        regional[tuple(sorted((a, b)))].append(unit.name)
legs = {tuple(sorted((tuple(c["start"][1:]), tuple(c["end"][1:])))) for c in catalogue["cases"]}
overlap = [dict(stops=pair, authors=sources, controls=pair in legs)
           for pair, sources in regional.items() if len(sources) > 1 or pair in legs]
(out / "regional-controls.json").write_text(json.dumps(overlap, indent=2) + "\n")
print("Regional pairs with exact repetitions or matching controls", len(overlap))

# Enforce reviewed fixture identity independently from the compiled reflection inventory.
pins = Path("scripts/reviewed-fixtures.tsv")
current = "".join(f"{value['sha256']}\t{name}\n" for name, value in sorted(usage.items()))
if "--review" in sys.argv:
    pins.write_text(current)
if pins.read_text() != current:
    raise SystemExit("Fixture identities changed. Review source evidence before refreshing hashes")

# Source lineage of the unfiltered route assertions and the GPS controls.
directory = json.loads(Path("Passage.Routing/Network/Data/Graph/port-coordinates.json").read_text())
cases = json.loads((root / "Fixtures/sampled-voyage-routes.json").read_text())["cases"]
controls = json.loads((root / "Fixtures/random-port-approach-controls.json").read_text())["cases"]
modes = Counter()
alternate = []
unknown = []
for case in cases:
    label = case["id"]
    if "-" not in label:
        unknown.append(label)
        continue
    left, right = label.split("-", 1)
    for name, code in [("departure", left), ("arrival", right)]:
        endpoint = case[name]
        if code == "GPS":
            modes["gps"] += 1
        elif code not in directory:
            unknown.append([label, code])
        elif directory[code] != [endpoint["longitude"], endpoint["latitude"]]:
            alternate.append([label, code, endpoint])
        else:
            modes["exact"] += 1
variants = [row["code"] for row in controls if row["code"] not in directory]
evidence = dict(positions=modes, alternatePositions=alternate, unresolvedCodes=unknown, namedVariants=variants,
                reviewedCoastControls=len(controls), primaryControlsWithoutSampledGPS=sorted(set(catalogue["primary"])-{row["id"].split("-")[0] for row in cases if row["id"].endswith("-GPS")}))
(out / "sampled-controls.json").write_text(json.dumps(evidence, indent=2, sort_keys=True) + "\n")
print("Sampled controls", dict(modes), "alternate positions", len(alternate), "unresolved", unknown, "variants", variants)
