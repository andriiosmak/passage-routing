#!/usr/bin/env python3
"""Reproduce the bounded Sydney land correction from pinned offline OSM inputs."""
import argparse
import gzip
import hashlib
import json
import zipfile
from pathlib import Path

import shapefile
from shapely import from_wkb
from shapely.geometry import MultiPolygon, box, shape
from shapely.ops import unary_union

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--osm-land', type=Path, required=True)
parser.add_argument('--water', type=Path, required=True)
parser.add_argument('--output', type=Path, required=True)
region_option = parser.add_mutually_exclusive_group()
region_option.add_argument('--bradleys-head', action='store_true', help='Build the separate Bradleys Head correction.')
region_option.add_argument('--rangitoto', action='store_true', help='Build the separate Rangitoto correction.')
args = parser.parse_args()

def sha256(path):
    digest = hashlib.sha256()
    with path.open('rb') as source:
        for block in iter(lambda: source.read(1024 * 1024), b''):
            digest.update(block)
    return digest.hexdigest()

if sha256(args.osm_land) != '84e76612d9fd7f15e0ee52ea956fbf7529a67576a175d1d5aa4021c9ddc20e24':
    raise SystemExit('Unexpected OSM land archive; review and pin a new source explicitly.')
if sha256(args.water) != 'a4fca39d3b6418e9d7984d5d9f5842f372c3f73b98a46a0726878334ed3f1654':
    raise SystemExit('Unexpected harbour-water layer; review correction against its replacement.')
if args.bradleys_head:
    region = box(151.232, -33.861, 151.26, -33.836)
elif args.rangitoto:
    region = box(174.82, -36.81, 174.93, -36.70)
else:
    region = box(151.18, -33.88, 151.24, -33.84)
with zipfile.ZipFile(args.osm_land) as archive:
    base = 'land-polygons-split-4326/land_polygons'
    reader = shapefile.Reader(shp=archive.open(base + '.shp'), shx=archive.open(base + '.shx'), dbf=archive.open(base + '.dbf'))
    pieces = []
    for item in reader.iterShapes(bbox=region.bounds):
        geometry = shape(item.__geo_interface__)
        if not geometry.is_valid:
            geometry = geometry.buffer(0)
        pieces.append(geometry.intersection(region))
land = unary_union(pieces)
with gzip.open(args.water, 'rb') as source:
    water = from_wkb(source.read())
# OSM coastline polygons include the enclosed harbour as land. Preserve explicitly
# mapped harbour water while restoring the omitted CBD/Barangaroo peninsula.
water = unary_union([part for part in water.geoms if part.intersects(region)])
correction = land.difference(water)
if correction.geom_type == 'Polygon':
    correction = MultiPolygon([correction])
if correction.is_empty or not correction.is_valid:
    raise SystemExit('Invalid Sydney correction.')
with args.output.open('wb') as target:
    with gzip.GzipFile(filename='', mode='wb', fileobj=target, mtime=0) as compressed:
        compressed.write(correction.wkb)
print(json.dumps({'sha256': sha256(args.output), 'bytes': args.output.stat().st_size, 'extent': region.bounds}))
