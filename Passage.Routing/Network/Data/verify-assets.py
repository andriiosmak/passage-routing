"""Verify that each embedded routing resource belongs to the project and matches the manifest."""
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET

data = Path(__file__).resolve().parent
project = data.parent.parent
manifest = json.loads((data / "assets.json").read_text())
resources = [
    path.resolve()
    for item in ET.parse(project / "Passage.Routing.csproj").iter("EmbeddedResource")
    if item.attrib.get("LogicalName") not in ("Passage.Routing.AssetManifest", "Passage.Routing.Shoreline")
    for path in project.glob(item.attrib["Include"])
]
roots = (data / "Graph", data / "Geography", project / "Approaches" / "Data")
if not (all(root.is_dir() for root in roots)):
    raise SystemExit("Missing routing data directory")
expected = {path.resolve() for root in roots for path in root.rglob("*") if path.is_file()}
if not (set(resources) == expected and len(set(resources)) == len(resources)):
    raise SystemExit("Unused or duplicate runtime data resource")
keys = {path.relative_to(project).as_posix(): path for path in resources}
if not (set(keys) == set(manifest)):
    raise SystemExit("Manifest inventory differs from project")
for key, path in keys.items():
    content = path.read_bytes()
    if not (manifest[key]["bytes"] == len(content)):
        raise SystemExit(key)
    if not (manifest[key]["sha256"] == hashlib.sha256(content).hexdigest()):
        raise SystemExit(key)
print(f"Verified {len(resources)} routing assets.")
