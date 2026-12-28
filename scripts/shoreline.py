"""Verify or stage a shoreline without fetching the original polygons."""
import argparse
import hashlib
import json
import shutil
import sqlite3
import subprocess
import sys
from pathlib import Path

root = Path(__file__).resolve().parents[1]
builder = root / "Passage.Routing/Tools/build-global-land-index.py"
manifest, = (root / "Passage.Routing/Network/Data/External").glob("*/*/manifest.json")
pin = json.loads(manifest.read_text())
if manifest.parent.name != pin["dataset_version"][:10]:
    raise ValueError("Manifest date differs from the selected directory")


def digest(path):
    with path.open("rb") as stream:
        checksum = hashlib.sha256()
        for block in iter(lambda: stream.read(4194304), b""):
            checksum.update(block)
        return checksum.hexdigest()


def verify(path, data):
    if path.stat().st_size != data["index_bytes"] or digest(path) != data["index_sha256"]:
        raise ValueError("Index differs from the selected package manifest")
    db = sqlite3.connect(path.resolve().as_uri() + "?mode=ro", uri=True)
    try:
        meta = dict(db.execute("SELECT key, value FROM metadata"))
        if (meta["schema_version"] != "1" or meta["coverage_extent"] != "-180,-90,180,83.665"
                or meta["dataset_version"] != data["dataset_version"]
                or meta["source_shapefile_sha256"] != data["shapefile_sha256"]
                or db.execute("PRAGMA quick_check").fetchone() != ("ok",)):
            raise ValueError("Invalid index metadata or SQLite integrity")
        for table in ("shapes", "shape_bounds"):
            if db.execute("SELECT count(*) FROM " + table).fetchone()[0] != data["features"]:
                raise ValueError("Feature count mismatch")
    finally:
        db.close()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=["verify", "stage", "build"])
    parser.add_argument("index", type=Path)
    parser.add_argument("--inputs", type=Path, default=root / "scripts/inputs.json")
    parser.add_argument("--output", type=Path, default=Path("artifacts"))
    parser.add_argument("--source", type=Path)
    parser.add_argument("--archive", type=Path)
    args = parser.parse_args()
    record = json.loads(args.inputs.read_text())
    existing = json.loads((root / "scripts/inputs.json").read_text())
    if record == existing:
        verify(args.index, pin)
        if args.mode != "stage":
            print("Verified existing index. Reuse", pin["index_sha256"])
            return
        args.output.mkdir(parents=True, exist_ok=False)
        shutil.copyfile(args.index, args.output / "land-index.sqlite")
        shutil.copyfile(manifest, args.output / "manifest.json")
        verify(args.output / "land-index.sqlite", pin)
    else:
        if args.mode != "build" or not args.source or not args.archive:
            parser.error("Changed inputs require build with --source and --archive")
        if digest(args.source) != record["shapefile_sha256"] or digest(args.archive) != record["archive_sha256"]:
            raise ValueError("Unexpected source files")
        if record["revision"] == existing["revision"] and record["shapefile_sha256"] == existing["shapefile_sha256"]:
            raise ValueError("Reuse existing geometry or increment the builder revision")
        args.output.mkdir(parents=True, exist_ok=False)
        target = args.output / "land-index.sqlite"
        subprocess.run([sys.executable, builder, "--source", args.source, "--archive", args.archive,
                        "--output", target, "--date", record["dataset_version"]], check=True)
        target.with_suffix(".sqlite.manifest.json").rename(args.output / "manifest.json")
        data = json.loads((args.output / "manifest.json").read_text())
        verify(target, data)
        if data["index_sha256"] == pin["index_sha256"]:
            print("Identical output. Retain the previous release.")
    (args.output / "SHA256SUMS").write_text(digest(args.output / "land-index.sqlite") + "  land-index.sqlite\n")


if __name__ == "__main__":
    main()
