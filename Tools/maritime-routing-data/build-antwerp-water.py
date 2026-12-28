#!/usr/bin/env python3
"""Rebuild the bounded Antwerp river and fairway assets from the retained OSM sources."""
from pathlib import Path

from polygon_export import export_polygons

root = Path(__file__).resolve().parents[2]
for kind in ("water", "land"):
    source = root / "Tools/maritime-routing-data/regions" / f"antwerp-scheldt-{kind}.geojson"
    target = root / "Passage.Routing/Network/Data/Geography" / kind.title() / f"{kind}-antwerp-scheldt.wkb.gz"
    export_polygons(source, target, allow_single=True)
