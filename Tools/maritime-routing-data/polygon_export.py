"""Validate retained regional geometry before atomically replacing a reproducible asset."""
import gzip
import json
import os
from tempfile import NamedTemporaryFile

from shapely.geometry import MultiPolygon, shape


def export_polygons(source, target, *, allow_single=False):
    geometry = shape(json.loads(source.read_text())["geometry"])
    if not geometry.is_valid or geometry.is_empty:
        raise ValueError(f"Empty or invalid geometry in {source.name}")
    if allow_single and geometry.geom_type == "Polygon":
        geometry = MultiPolygon([geometry])
    if geometry.geom_type != "MultiPolygon":
        raise ValueError(f"Expected MultiPolygon in {source.name}")
    temporary = None
    try:
        with NamedTemporaryFile(dir=target.parent, delete=False) as output:
            temporary = type(target)(output.name)
            with gzip.GzipFile(filename="", mode="wb", fileobj=output, mtime=0) as stream:
                stream.write(geometry.wkb)
        temporary.chmod(0o644)
        os.replace(temporary, target)
    finally:
        if temporary is not None:
            temporary.unlink(missing_ok=True)
