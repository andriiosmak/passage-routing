"""Rebuild bounded Japanese and Korean harbour land from the pinned OSM index and Oita basin."""
import gzip
import hashlib
import json
import sqlite3
import struct
from pathlib import Path

import shapefile
from shapely import from_wkb
from shapely.geometry import box, shape
from shapely.ops import unary_union

data = Path(__file__).resolve().parents[2] / "Passage.Routing/Network/Data"
index = data / "External/land-polygons-split-4326/2026-12-22/land-index.sqlite"
layers = json.loads((data / "Geography/geographic-layers.json").read_text())
assets = json.loads((data / "assets.json").read_text())


def polygon(record):
    # The index stores the unmodified little-endian shape payload, without the record header.
    kind, count, size = struct.unpack_from("<i32xii", record)
    if kind != 5 or len(record) != 44 + 4 * count + 16 * size:
        raise ValueError("Expected a two-dimensional polygon")
    parts = struct.unpack_from(f"<{count}i", record, 44)
    points = list(struct.iter_unpack("<dd", record[44 + 4 * count:]))
    return shape(shapefile.Shape(shapeType=kind, points=points, parts=list(parts)).__geo_interface__)


def build(db, window):
    code = window["resource"].split(".")[-1][:5].lower()
    west, south, east, north = window["bounds"]
    area = box(west, south, east, north)
    rows = db.execute(
        """SELECT shape_record FROM shapes JOIN shape_bounds USING(id)
           WHERE min_lon <= ? AND max_lon >= ? AND min_lat <= ? AND max_lat >= ? ORDER BY id""",
        (east, west, north, south),
    )
    land = unary_union([polygon(record).intersection(area) for record, in rows])
    if code == "jpoit":
        # The coastline closes the industrial basin. Keep the mapped harbour water and its quay edges.
        key = "Network/Data/Geography/Water/water-cargo-harbours-osm.wkb.gz"
        raw = (data.parent.parent / key).read_bytes()
        if hashlib.sha256(raw).hexdigest() != assets[key]["sha256"]:
            raise ValueError("Unexpected cargo water layer")
        water = from_wkb(gzip.decompress(raw))
        land = land.difference(unary_union([p for p in water.geoms if area.intersects(p)]))
    if land.is_empty or not land.is_valid or land.geom_type not in ("Polygon", "MultiPolygon"):
        raise ValueError(f"Invalid {code} coastline")
    target = data / f"Geography/Land/land-{code}-coast-osm.wkb.gz"
    with target.open("wb") as output:
        with gzip.GzipFile(filename="", mode="wb", fileobj=output, mtime=0) as compressed:
            compressed.write(land.wkb)


if __name__ == "__main__":
    digest = hashlib.sha256()
    with index.open("rb") as source:
        for block in iter(lambda: source.read(1024 * 1024), b""):
            digest.update(block)
    if digest.hexdigest() != "2d937e89278371f43ffa7db1fe31d5bf38e43a68537cb21ace85cbfa707e5af7":
        raise ValueError("Expected the December 22, 2026 land index")
    with sqlite3.connect(index.as_uri() + "?mode=ro", uri=True) as connection:
        for region in layers["landReplacements"]:
            if region["resource"].endswith(("JapanHarbourLand", "KoreaHarbourLand")):
                build(connection, region)
