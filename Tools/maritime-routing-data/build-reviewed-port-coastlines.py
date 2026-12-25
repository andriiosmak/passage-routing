#!/usr/bin/env python3
"""Build the three bounded OSM coastline corrections from retained source polygons."""
import gzip
import json
from pathlib import Path

from shapely.geometry import shape

root = Path(__file__).resolve().parents[2]
for port in ("lianyungang", "seattle", "vancouver"):
    source = root / "Tools/maritime-routing-data/regions" / f"{port}-review-coastline.geojson"
    target = root / "Passage.Routing/Network/Data/Geography/Land" / f"land-{port}-review.wkb.gz"
    geometry = shape(json.loads(source.read_text())["geometry"])
    if geometry.geom_type != "MultiPolygon" or not geometry.is_valid or geometry.is_empty:
        raise ValueError(f"Invalid coastline source for {port}")
    with target.open("wb") as output:
        with gzip.GzipFile(filename="", mode="wb", fileobj=output, mtime=0) as compressed:
            compressed.write(geometry.wkb)
