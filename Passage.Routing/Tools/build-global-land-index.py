#!/usr/bin/env python3
"""Build a read-only SQLite R*Tree index from osmdata.de's split land shapefile."""

from __future__ import annotations

import argparse
import hashlib
import json
import sqlite3
import struct
import time
from pathlib import Path


SOURCE_DATE = "2026-12-22T08:00:00Z"
SOURCE_NAME = "OpenStreetMap land polygons, split into grid with slight overlap"
LICENSE = "ODbL-1.0"


def file_sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(8 * 1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def build(source: Path, output: Path, archive: Path | None, date: str = SOURCE_DATE) -> None:
    started = time.perf_counter()
    source_hash = file_sha256(source)
    archive_hash = file_sha256(archive) if archive else None
    if output.exists():
        raise FileExistsError(f"Refusing to overwrite existing index: {output}")
    output.parent.mkdir(parents=True, exist_ok=True)
    db = sqlite3.connect(output)
    try:
        db.execute("PRAGMA journal_mode=OFF")
        db.execute("PRAGMA synchronous=OFF")
        db.execute("PRAGMA temp_store=MEMORY")
        db.executescript("""
            CREATE TABLE metadata (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE shapes (id INTEGER PRIMARY KEY, shape_record BLOB NOT NULL);
            CREATE VIRTUAL TABLE shape_bounds USING rtree(id, min_lon, max_lon, min_lat, max_lat);
        """)
        count = 0
        with source.open("rb") as stream:
            header = stream.read(100)
            if len(header) != 100 or struct.unpack_from("<i", header, 32)[0] not in (5, 15, 25):
                raise ValueError("Expected an ESRI Polygon shapefile")
            batch = []
            while True:
                record_header = stream.read(8)
                if not record_header:
                    break
                if len(record_header) != 8:
                    raise ValueError("Truncated shapefile record header")
                _, words = struct.unpack(">2i", record_header)
                content = stream.read(words * 2)
                if len(content) != words * 2:
                    raise ValueError("Truncated shapefile record")
                if len(content) < 4:
                    raise ValueError("Invalid polygon record")
                kind = struct.unpack_from("<i", content)[0]
                if kind == 0:
                    continue
                if kind not in (5, 15, 25) or len(content) < 36:
                    raise ValueError(f"Unsupported shapefile geometry type {kind}")
                min_lon, min_lat, max_lon, max_lat = struct.unpack_from("<4d", content, 4)
                count += 1
                batch.append((count, content, min_lon, max_lon, min_lat, max_lat))
                if len(batch) == 5000:
                    db.executemany("INSERT INTO shapes VALUES (?, ?)", ((r[0], r[1]) for r in batch))
                    db.executemany("INSERT INTO shape_bounds VALUES (?, ?, ?, ?, ?)", ((r[0], r[2], r[3], r[4], r[5]) for r in batch))
                    db.commit()
                    batch.clear()
            if batch:
                db.executemany("INSERT INTO shapes VALUES (?, ?)", ((r[0], r[1]) for r in batch))
                db.executemany("INSERT INTO shape_bounds VALUES (?, ?, ?, ?, ?)", ((r[0], r[2], r[3], r[4], r[5]) for r in batch))
        metadata = {
            "schema_version": "1",
            "dataset_version": date,
            "source": SOURCE_NAME,
            "source_url": "https://osmdata.openstreetmap.de/data/land-polygons.html",
            "license": LICENSE,
            "attribution": "© OpenStreetMap contributors",
            "source_shapefile_sha256": source_hash,
            "source_archive_sha256": archive_hash or "not-provided",
            "feature_count": str(count),
            "coverage_extent": "-180,-90,180,83.665",
            "shape_encoding": "ESRI Shapefile Polygon record content, little-endian",
        }
        db.executemany("INSERT INTO metadata VALUES (?, ?)", metadata.items())
        db.commit()
        db.execute("PRAGMA optimize")
    finally:
        db.close()
    manifest = {
        "dataset_version": date,
        "source": SOURCE_NAME,
        "license": LICENSE,
        "attribution": "© OpenStreetMap contributors",
        "shapefile_sha256": source_hash,
        "archive_sha256": archive_hash,
        "features": count,
        "index_bytes": output.stat().st_size,
        "index_sha256": file_sha256(output),
        "build_seconds": round(time.perf_counter() - started, 3),
    }
    output.with_suffix(output.suffix + ".manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
    print(json.dumps(manifest, indent=2))


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, required=True, help="extracted land_polygons.shp")
    parser.add_argument("--output", type=Path, required=True, help="output sqlite file")
    parser.add_argument("--archive", type=Path, help="optional source zip to include its checksum")
    parser.add_argument("--date", default=SOURCE_DATE)
    args = parser.parse_args()
    build(args.source, args.output, args.archive, args.date)


if __name__ == "__main__":
    main()
