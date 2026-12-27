from collections import Counter
from pathlib import Path
import runpy

gate = runpy.run_path(str(Path(__file__).with_name("test-report.py")))
root = gate["root"]
discover = gate["discovered"]
expected = discover(root / "discovery.txt")
seen = Counter()
for suite in gate["groups"]:
    cases = discover(root / (suite + ".txt"))
    print(suite, len(cases))
    seen.update(cases)
if seen != Counter(expected):
    raise SystemExit(f"Missing {sorted(expected-seen.keys())[:5]}, repeated {seen.most_common(3)}")
reviewed = Path("scripts/reviewed-tests.txt").read_text().splitlines()
baseline = set(reviewed)
if len(reviewed) != len(baseline):
    raise SystemExit("Repeated reviewed case")
if baseline != expected:
    raise SystemExit(f"Review case changes. Removed {sorted(baseline-expected)[:5]}, added {sorted(expected-baseline)[:5]}")
