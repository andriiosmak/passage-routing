#!/usr/bin/env python3
"""Rebuild the bounded Dubai transit land asset from the retained OSM coastline."""
from pathlib import Path

from polygon_export import export_polygons

root = Path(__file__).resolve().parents[2]
source = root / "Tools/maritime-routing-data/regions/dubai-transit-coastline.geojson"
target = root / "Passage.Routing/Network/Data/Geography/Land/land-dubai-transit.wkb.gz"
export_polygons(source, target, allow_single=True)
