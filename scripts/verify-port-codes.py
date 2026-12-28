"""Compare a headerless PostgreSQL export of Ports.Unlocode with the embedded routing directory."""
import json
from collections import Counter
from pathlib import Path
import sys

directory = Path(__file__).resolve().parents[1] / "Passage.Routing/Network/Data/Graph/port-coordinates.json"
codes = Counter(line.strip() for line in sys.stdin)
router = Counter(json.loads(
    directory.read_text(encoding="utf-8"),
    object_pairs_hook=lambda entries: [code for code, _ in entries],
))
missing = sorted(codes.keys() - router.keys())
extra = sorted(router.keys() - codes.keys())
duplicates = sorted(code for code in codes.keys() | router.keys() if codes[code] > 1 or router[code] > 1)
print(f"Database {len(codes)}, routing library {len(router)}")
for label, values in [("Database only", missing), ("Library only", extra), ("Duplicates", duplicates)]:
    print(f"{label} ({len(values)})", *values)
if not codes or missing or extra or duplicates or "" in codes:
    sys.exit(1)
