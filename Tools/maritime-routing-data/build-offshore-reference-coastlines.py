#!/usr/bin/env python3
"""Rebuild the complete bounded offshore reference land from retained OSM sources."""
from pathlib import Path

from polygon_export import export_polygons

root = Path(__file__).resolve().parents[2]
for region in ("lianyungang-offshore", "dammam"):
    source = root / "Tools/maritime-routing-data/regions" / f"{region}-reference-land.geojson"
    target = root / "Passage.Routing/Network/Data/Geography/Land" / f"land-{region}-reference.wkb.gz"
    export_polygons(source, target)
