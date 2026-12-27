"""Review changes to explicit guards and recovery sites against the tested source."""
from pathlib import Path
from collections import Counter
from hashlib import sha256
import csv
import re
import sys

source = Path("Passage.Routing")
review = Path("scripts/failure-paths.tsv")
report = Path("Passage.Routing.Tests/TestResults")
report.mkdir(parents=True, exist_ok=True)
pattern = re.compile(r'\b(?:throw|ThrowIf\w*|catch|IsCancellationRequested|FromException|FromCanceled)\b|\breturn (?:false|null);|=>\s*(?:false|null)[,;]')
members = re.compile(r'^    (?:public|private|internal|protected) .*?\b(\w+)(?:<[^>]+>)?\(')
sites = {}
duplicates = Counter()
for file in sorted(source.rglob("*.cs")):
    if {"obj", "bin"} & set(file.parts):
        continue
    member = file.stem
    lines = file.read_text().splitlines()
    for number, line in enumerate(lines, 1):
        match = members.match(line)
        if match:
            member = match[1]
        if line.strip().startswith("//") or not pattern.search(line):
            continue
        statement = line.strip()
        condition = lines[number-2].strip() if number > 1 else ""
        if condition == "{" and number > 2:
            condition = lines[number-3].strip()
        key = f"{file.stem}.{member}:{condition}:{statement}"
        duplicates[key] += 1
        identity = sha256(f"{key}:{duplicates[key]}".encode()).hexdigest()[:12]
        sites[identity] = (f"{file}:{number}", member, condition, statement)

headers = ["id", "member", "condition", "source", "scenario", "expectation", "status"]
if "--inventory" in sys.argv:
    if review.exists():
        sys.exit("Preserve reviewed entries. Compare the generated site report first.")
    with review.open("w") as output:
        writer = csv.writer(output, delimiter="\t", lineterminator="\n")
        writer.writerow(headers)
        for identity, (location, member, condition, statement) in sites.items():
            writer.writerow([identity, location.split(":")[0]+"."+member, condition, statement, "", "", "unresolved"])

with review.open() as stream:
    rows = list(csv.DictReader(stream, delimiter="\t"))
ids = Counter(row["id"] for row in rows)
if ids != Counter(sites.keys()):
    print("New or duplicated", (Counter(sites.keys()) - ids), "stale", ids - Counter(sites.keys()))
    sys.exit("Failure inventory changed")
suite = report / ("all.trx" if "full" in sys.argv else "exceptions.trx")
if "--results" in sys.argv:
    suite = Path(sys.argv[sys.argv.index("--results") + 1])
passed = set()
if suite.exists():
    from runpy import run_path
    reconciliation = run_path(str(Path(__file__).with_name("test-report.py")))
    expected = reconciliation["discovered"](report / ("all.txt" if suite.name == "all.trx" else "exceptions.txt"))
    observed = reconciliation["results"](suite)
    if expected != observed:
        print(f"Failure evidence differs: {len(expected - observed)} absent and {len(observed - expected)} unexpected.")
    methods = Counter(name.split("(")[0] for name in expected)
    outcomes = Counter(name.split("(")[0] for name in observed.intersection(expected))
    passed = {method for method, count in methods.items() if outcomes[method] == count}
counts = Counter()
with (report / "failure-coverage.tsv").open("w") as output:
    writer = csv.writer(output, delimiter="\t", lineterminator="\n")
    writer.writerow(["location", *headers, "execution"])
    for row in rows:
        result = "unresolved"
        if row["status"] == "reviewed" and row["scenario"] and row["expectation"]:
            result = "passed" if row["scenario"] in passed else "missing"
        elif row["status"] == "dead" and row["expectation"]:
            result = "dead"
        counts[result] += 1
        writer.writerow([sites[row["id"]][0], *row.values(), result])
print("Failure inventory", len(rows), dict(counts))
if "--inventory" not in sys.argv and (counts["unresolved"] or counts["missing"]):
    sys.exit("Release blocked. See TestResults/failure-coverage.tsv")
