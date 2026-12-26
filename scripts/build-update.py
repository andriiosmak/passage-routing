"""Only fetch new source after an explicit, reviewed dataset input change."""
import json
import subprocess
from pathlib import Path
from zipfile import ZipFile
from shoreline import digest, pin, root

inputs = root / "scripts/inputs.json"
request = json.loads((root / "scripts/request.json").read_text())
if request == json.loads(inputs.read_text()):
    print("Reuse", pin["index_sha256"])
else:
    if request["dataset_version"][:10] <= pin["dataset_version"][:10]:
        raise ValueError("Choose a new release date for a changed dataset")
    archive = Path("source.zip")
    subprocess.run(["curl", "--fail", "--location", "--proto", "=https", "--output", archive,
                    "https://osmdata.openstreetmap.de/download/land-polygons-split-4326.zip"], check=True)
    if digest(archive) != request["archive_sha256"]:
        raise ValueError("Source archive differs from the requested snapshot")
    with ZipFile(archive) as source:
        entry, = [name for name in source.namelist() if Path(name).name == "land_polygons.shp"]
        with source.open(entry) as stream, Path("land.shp").open("xb") as out:
            import shutil
            shutil.copyfileobj(stream, out)
    subprocess.run(["python3", "scripts/shoreline.py", "build", "land-index.sqlite",
                    "--inputs", "scripts/request.json", "--source", "land.shp", "--archive", archive], check=True)
