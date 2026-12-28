#!/usr/bin/env python3
"""Build the three bounded OSM coastline corrections from retained source polygons."""
from pathlib import Path

from polygon_export import export_polygons

root = Path(__file__).resolve().parents[2]
for port in ("lianyungang", "seattle", "vancouver"):
    source = root / "Tools/maritime-routing-data/regions" / f"{port}-review-coastline.geojson"
    target = root / "Passage.Routing/Network/Data/Geography/Land" / f"land-{port}-review.wkb.gz"
    export_polygons(source, target)
