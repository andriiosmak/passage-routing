"""Compare the two exported pre-consolidation VSTest lists with current discovery."""
from collections import Counter, defaultdict
from pathlib import Path
import csv
import runpy
import json
import re
import sys

if len(sys.argv) != 3:
    sys.exit("Provide original engine and self lists in that order")
verify = runpy.run_path(str(Path(__file__).with_name("test-report.py")))
folder = Path("Passage.Routing.Tests/TestResults")
reference = Path("scripts/reviewed-tests.txt").read_text().splitlines()
def cases(path):
    result = [line.strip() for line in Path(path).read_text().splitlines()
              if line.startswith("    Passage.Routing.Tests.")]
    if not result:
        sys.exit(f"Empty input: {path}")
    return [verify["reviewed_name"](name, reference) for name in result]


def method(name):
    return name.partition("(")[0]


credit = {label: leg["test"] for leg in json.loads(Path("scripts/reviewed-ports.json").read_text())["cases"]
          for label in leg["checks"]}
candidate = set(cases(folder / "discovery.txt"))
before = Counter()
scenarios = defaultdict(list)
for group, source in zip(["engine", "self"], sys.argv[1:]):
    for name in cases(source):
        before[name] += 1
        target = name
        if ".PortBuildsBothWays(" in name:
            code, direction = re.findall(r'"([^"]+)"',name)[:2]
            target = credit[f"{code}-{direction}"]
        elif ".Invalid_networks_fail_loudly(" in name or ".Rejects_invalid_country_approach_definitions(" in name:
            # The old display truncated JSON data. The reviewed new IDs follow the original declaration order.
            ordinal = 1 + sum(1 for old, _ in scenarios[method(name)] if old == group)
            target = next(entry for entry in candidate
                          if method(entry) == method(name) and f'case-{ordinal:02}' in entry)
        if ".NorthAmericanPortTests." in name and target not in candidate:
            positions = re.findall(r": (-?[0-9.]+)", name)
            assert len(positions) == 4
            reverse = tuple(map(float, positions[2:] + positions[:2]))
            target = next(case for case in candidate if method(case) == method(name)
                          and tuple(map(float, re.findall(r": (-?[0-9.]+)", case))) == reverse)
        if target not in candidate:
            sys.exit("Lost baseline: " + name)
        scenarios[method(name)].append((group, target))
seen = set()
with (folder / "legacy-map.tsv").open("w") as stream:
    writer = csv.writer(stream, delimiter="\t", lineterminator="\n")
    writer.writerow(["prior project", "prior display", "occurrence", "current case", "mapping"])
    occurrences = Counter()
    for label, source in zip(["engine", "self"], sys.argv[1:]):
        for name in cases(source):
            group, target = scenarios[method(name)].pop(0)
            occurrences[name] += 1
            kind = "shared direction" if target in seen else "retained" if target == name else "identified row"
            writer.writerow([label, name, occurrences[name], target, kind])
            seen.add(target)
    for name in sorted(candidate - seen):
        writer.writerow(["", "", "", name, "added"])
print(sum(before.values()), "original rows,", len(before), "distinct original displays,",
      len(seen), "retained cases,", len(candidate-seen), "added,", len(candidate), "current")
