#!/usr/bin/env python3
"""Rebuild the complete bounded offshore reference land from retained OSM sources."""
import gzip
import json
from pathlib import Path

from shapely.geometry import shape

root = Path(__file__).resolve().parents[2]
for region in ("lianyungang-offshore", "dammam"):
    source = root / "Tools/maritime-routing-data/regions" / f"{region}-reference-land.geojson"
    target = root / "Passage.Routing/Network/Data/Geography/Land" / f"land-{region}-reference.wkb.gz"
    geometry = shape(json.loads(source.read_text())["geometry"])
    if geometry.geom_type != "MultiPolygon" or not geometry.is_valid or geometry.is_empty:
        raise ValueError(f"Invalid offshore reference source for {region}")
    with target.open("wb") as output:
        with gzip.GzipFile(filename="", mode="wb", fileobj=output, mtime=0) as compressed:
            compressed.write(geometry.wkb)
