#!/usr/bin/env python3
"""Rebuild the bounded Antwerp river and fairway assets from the retained OSM sources."""
import gzip
import json
from pathlib import Path

from shapely.geometry import MultiPolygon, shape

root = Path(__file__).resolve().parents[2]
for kind in ("water", "land"):
    source = root / "Tools/maritime-routing-data/regions" / f"antwerp-scheldt-{kind}.geojson"
    target = root / "Passage.Routing/Network/Data/Geography" / kind.title() / f"{kind}-antwerp-scheldt.wkb.gz"
    geometry = shape(json.loads(source.read_text())["geometry"])
    if not geometry.is_valid or geometry.is_empty:
        raise ValueError(f"Invalid Antwerp {kind} source")
    polygons = list(geometry.geoms) if geometry.geom_type == "MultiPolygon" else [geometry]
    if any(polygon.geom_type != "Polygon" for polygon in polygons):
        raise ValueError("Expected polygonal Antwerp geography")
    with target.open("wb") as output:
        with gzip.GzipFile(filename="", mode="wb", fileobj=output, mtime=0) as compressed:
            compressed.write(MultiPolygon(polygons).wkb)
