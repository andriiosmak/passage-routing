#!/usr/bin/env python3
"""Rebuild the bounded Dubai transit land asset from the retained OSM coastline."""
import gzip
import json
from pathlib import Path

from shapely.geometry import MultiPolygon, shape

root = Path(__file__).resolve().parents[2]
source = root / "Tools/maritime-routing-data/regions/dubai-transit-coastline.geojson"
target = root / "Passage.Routing/Network/Data/Geography/Land/land-dubai-transit.wkb.gz"
geometry = shape(json.loads(source.read_text())["geometry"])
if not geometry.is_valid or geometry.is_empty:
    raise ValueError("Invalid Dubai coastline source")
polygons = list(geometry.geoms) if geometry.geom_type == "MultiPolygon" else [geometry]
if any(polygon.geom_type != "Polygon" for polygon in polygons):
    raise ValueError("Expected polygonal Dubai coastline")
with target.open("wb") as output:
    with gzip.GzipFile(filename="", mode="wb", fileobj=output, mtime=0) as compressed:
        compressed.write(MultiPolygon(polygons).wkb)
