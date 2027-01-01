"""Pin reviewed inputs and calculate directional credit from actual xUnit results."""
import csv
import json
import re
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
reviewed_all = Path("scripts/reviewed-tests.txt").read_text().splitlines()
indexed_names = {line for line in reviewed_all if ".IndexedPortBuildsBothWays(" in line}
if {line.replace(".PortBuildsBothWays(", ".IndexedPortBuildsBothWays(") for line in planned} != indexed_names:
    sys.exit("Indexed port discovery differs from reviewed directions")
if planned != set(credit):
    sys.exit("Port discovery differs from reviewed directions")
print(f"{len(primary)} primary, {len(partners-primary)} partner only, {len(primary|partners)} codes, "
      f"{len(cases)//2} pairs, {len(cases)} directions, {len(controls)*2-len(cases)} repeated calculations removed, "
      f"{len(plan['overrides'])} codes with alternate pins")
if len(sys.argv) > 1 and sys.argv[1].endswith(".trx"):
    import runpy
    route_results = runpy.run_path(str(Path(__file__).with_name("test-report.py")))["route_results"]
    results = route_results(sys.argv[1]) or ET.parse(sys.argv[1]).findall(".//{*}UnitTestResult")
    summary = {}
    for profile in ("legacy", "indexed"):
        expected = {name.replace(".PortBuildsBothWays(", ".IndexedPortBuildsBothWays(") if profile == "indexed" else name: checks
                    for name, checks in credit.items()}
        identity = re.compile(r'\(code: "([^"]+)", direction: "([^"]+)"\)$')
        seen = set()
        final = defaultdict(int)
        failures = []
        clean = set()
        fallback = 0
        for row in results:
            name = row.get("testName")
            if not name:
                sys.exit("Port evidence requires a test name")
            if name not in expected:
                if (".IndexedPortBuildsBothWays(" in name or ".PortBuildsBothWays(" in name) and (
                        (".IndexedPortBuildsBothWays(" in name) == (profile == "indexed")):
                    sys.exit(f"Unexpected directional row {name}")
                continue
            if name in seen:
                sys.exit(f"Duplicate port row {name}")
            seen.add(name)
            records = [json.loads(line.strip()[12:]) for line in (row.findtext(".//{*}StdOut") or "").splitlines()
                       if line.strip().startswith("PORT_RESULT ")]
            if len(records) != 1:
                sys.exit(f"Expected one port record for {name}")
            record = records[0]
            pin = identity.search(name)
            if not isinstance(record, dict) or not pin or pin.groups() != (record.get("code"), record.get("direction")):
                sys.exit(f"Port record has the wrong control or direction for {name}")
            if (type(record["schema"]) is not int or record["schema"] != 1 or record["profile"] != profile or
                    f'{record["code"]}-{record["direction"]}' not in expected[name] or
                    type(record["fallbackAttempted"]) is not bool):
                sys.exit(f"Invalid port evidence for {name}")
            if type(record["returned"]) is not bool:
                sys.exit(f"Missing return outcome for {name}")
            if record["returned"]:
                if type(record["uncertain"]) is not bool or not isinstance(record["status"], str):
                    sys.exit(f"Missing final validation for {name}")
                if record["status"] == "IndexedClear" and record["uncertain"]:
                    sys.exit(f"Conflicting final evidence for {name}")
            elif record["uncertain"] is not None or record["status"] is not None:
                sys.exit(f"Evidence without a route for {name}")
            final[record["status"] or "Rejected"] += 1
            if row.get("outcome") != "Passed":
                failures.append(name)
            fallback += record["fallbackAttempted"]
            if row.get("outcome") == "Passed" and record["returned"] is True and record["uncertain"] is False and record["status"] == "IndexedClear":
                clean.update(expected[name])
        missing = sorted(set(rows_key for values in expected.values() for rows_key in values) - clean)
        summary[profile] = dict(planned=len(expected), executed=len(seen), fallbackCases=fallback,
                                outcomes=dict(sorted(final.items())), failedTests=sorted(failures),
                                arrivals=sum(key.endswith("-Inbound") for key in clean),
                                departures=sum(key.endswith("-Outbound") for key in clean), missing=missing)
    (root / "TestResults" / "port-coverage.json").write_text(json.dumps(summary, indent=2) + "\n")
    for profile, result in summary.items():
        print(profile, "planned", result["planned"], "executed", result["executed"], "outcomes", result["outcomes"],
              "missing checks", len(result["missing"]))
    if any(group["missing"] for group in summary.values()):
        sys.exit(1)
