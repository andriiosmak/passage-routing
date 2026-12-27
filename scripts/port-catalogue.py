"""Pin reviewed inputs and calculate directional credit from actual xUnit results."""
import csv
import json
import sys
from pathlib import Path
from collections import defaultdict
import xml.etree.ElementTree as ET

root = Path("Passage.Routing.Tests")
with open("regression list.csv", encoding="utf-8-sig") as source:
    listed = [row[0] for row in list(csv.reader(source))[1:]]
with (root / "port-controls.csv").open() as source:
    controls = list(csv.reader(source))[1:]
directory = json.loads(Path("Passage.Routing/Network/Data/Graph/port-coordinates.json").read_text())
primary = {row[0] for row in controls}
partners = {row[3] for row in controls}
if len(listed) != len(set(listed)) or len(primary) != len(controls) or set(listed) != primary | {"DEKIE"}:
    sys.exit("Reviewed list and control identities disagree")
if "DEKIE" in directory or (primary | partners) - directory.keys():
    sys.exit("Revisit directory eligibility and the Kiel exclusion")
pins = defaultdict(set)
cases = {}
credit = defaultdict(list)
rows = {row[0]: row for row in controls}
for code in listed:
    if code == "DEKIE":
        continue
    a, lat, lon, b, lat2, lon2 = rows[code]
    start = (a, float(lat), float(lon))
    end = (b, float(lat2), float(lon2))
    for port, y, x in [start, end]:
        pins[port].add((y, x))
    for direction, leg in [("Inbound", (end, start)), ("Outbound", (start, end))]:
        name = cases.setdefault(leg, f'Passage.Routing.Tests.PortRegressionTests.PortBuildsBothWays(code: "{a}", direction: "{direction}")')
        credit[name].append(f"{a}-{direction}")
plan = dict(primary=sorted(primary), partnerOnly=sorted(partners-primary),
            overrides={code: sorted(values) for code, values in pins.items()
                       if any([x, y] != directory[code] for y, x in values)},
            cases=[dict(id=f"{a[0]}-{b[0]}-legacy", start=a, end=b, checks=credit[name], test=name)
                   for (a, b), name in cases.items()])
sampled = json.loads((root / "Fixtures/sampled-voyage-routes.json").read_text())["cases"]
gps = [sample["id"] for sample in sampled if sample["id"].endswith("-GPS")]
plan["gpsControls"] = sorted(gps)
plan["excluded"] = {"DEKIE": "No current directory record. Preserve the independent Kiel fjord regression."}
plan["profile"] = {"endpointKind": "port", "entry": "GetRouteAsync", "options": "default",
                   "checks": "water endpoints, geometry markers, distance, fairway and clearance diagnostics",
                   "coordinateOrder": "code, latitude, longitude",
                   "coordinateSource": "port-controls.csv with exact directory matches resolved by code"}
review = Path("scripts/reviewed-ports.json")
contents = json.dumps(plan, indent=2, sort_keys=True) + "\n"
if "--review" in sys.argv:
    review.write_text(contents)
if review.read_text() != contents:
    sys.exit("Port inputs changed. Inspect the diff from python3 scripts/port-catalogue.py --review")
planned = {line for line in Path("scripts/reviewed-tests.txt").read_text().splitlines() if ".PortBuildsBothWays(" in line}
if planned != set(credit):
    sys.exit("Port discovery differs from reviewed directions")
print(f"{len(primary)} primary, {len(partners-primary)} partner only, {len(primary|partners)} codes, "
      f"{len(cases)//2} pairs, {len(cases)} directions, {len(controls)*2-len(cases)} repeated calculations removed, "
      f"{len(plan['overrides'])} codes with alternate pins")
if len(sys.argv) > 1 and sys.argv[1].endswith(".trx"):
    results = ET.parse(sys.argv[1]).findall(".//{*}UnitTestResult")
    decisions = defaultdict(int)
    for result in results:
        if result.get("testName") not in credit:
            continue
        for line in (result.findtext(".//{*}StdOut") or "").splitlines():
            if "decision=" in line:
                decisions[line.split("decision=", 1)[1].split()[0]] += 1
    passed = {row.get("testName") for row in results if row.get("outcome") == "Passed"}
    covered = {item for name in passed for item in credit.get(name, [])}
    missing = sorted({item for values in credit.values() for item in values} - covered)
    outcomes = {row.get("testName"): row.get("outcome") for row in results if row.get("testName") in credit}
    arrival = sum(i.endswith("-Inbound") for i in covered)
    departure = sum(i.endswith("-Outbound") for i in covered)
    fallback = 0
    warned = set()
    for row in results:
        name = row.get("testName")
        if name not in credit:
            continue
        lines = row.findtext(".//{*}StdOut") or ""
        if "decision=fallback" in lines:
            fallback += 1
        if "warning=true" in lines.lower() or "validationuncertain=true" in lines.lower():
            warned.add(name)
    summary = dict(planned=len(credit), executed=len(outcomes), passed=len(passed & set(credit)),
                   explicitWarnings=sorted(warned), fallbackCases=fallback,
                   arrivals=arrival, departures=departure, missing=missing,
                   skipped=sum(status=="NotExecuted" for status in outcomes.values()),
                   failures=sum(status=="Failed" for status in outcomes.values()),
                   diagnostics=dict(decisions), gpsControls=len(gps),
                   warningEvidence="The catalogue asserts the returned uncertainty flag for every leg. Console diagnostics describe intermediate route attempts.")
    (root / "TestResults" / "port-coverage.json").write_text(json.dumps(summary, indent=2) + "\n")
    print("Arrivals", arrival, "departures",
          departure, "missing", missing)
    if missing or warned:
        sys.exit(1)
