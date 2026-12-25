#!/usr/bin/env python3
"""Build pinned offline coastline layers from controlled local files. Never downloads data."""
import argparse
from collections import defaultdict
import gzip
import hashlib
import io
import json
import math
from pathlib import Path
import shutil
import zipfile

import shapefile
from shapely import from_wkb
from shapely.geometry import LineString, MultiPolygon, box, shape
from shapely.ops import polygonize_full, unary_union
from shapely.prepared import prep
from shapely.strtree import STRtree

HERE = Path(__file__).resolve().parent


def checksum(path):
    digest = hashlib.sha256()
    with path.open('rb') as source:
        for chunk in iter(lambda: source.read(1024 * 1024), b''):
            digest.update(chunk)
    return digest.hexdigest()


def polygons(geometry):
    if geometry.is_empty:
        return []
    if geometry.geom_type == 'Polygon':
        return [geometry]
    if geometry.geom_type in ('MultiPolygon', 'GeometryCollection'):
        return [part for child in geometry.geoms for part in polygons(child)]
    return []


def write_layer(path, geometries):
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open('wb') as output:
        with gzip.GzipFile(filename='', mode='wb', fileobj=output, mtime=0) as compressed:
            compressed.write(MultiPolygon(geometries).wkb)
    print(path.name, path.stat().st_size, checksum(path), flush=True)


def read_layer(path):
    with gzip.open(path, 'rb') as source:
        return from_wkb(source.read())


def read_gshhg(archive, resolution, levels, mask=None):
    children = defaultdict(list)
    result = []
    prepared = prep(mask) if mask is not None else None
    for level in levels:
        stem = f'GSHHS_shp/{resolution}/GSHHS_{resolution}_L{level}'
        reader = shapefile.Reader(**{suffix: io.BytesIO(archive.read(stem + '.' + suffix))
                                    for suffix in ('shp', 'shx', 'dbf')})
        for record in reader.iterShapeRecords():
            if prepared is not None and not prepared.intersects(box(*record.shape.bbox)):
                continue
            geometry = shape(record.shape.__geo_interface__)
            if not geometry.is_valid:
                geometry = geometry.buffer(0)
            if mask is not None:
                geometry = geometry.intersection(mask)
            if geometry.is_empty:
                continue
            if level in (2, 4):
                children[int(record.record['parent_id'])].append(geometry)
            else:
                identity = int(record.record['id'].split('-')[0])
                prepared_geometry = prep(geometry)
                holes = [hole for hole in children.get(identity, []) if prepared_geometry.intersects(hole)]
                if holes:
                    geometry = geometry.difference(unary_union(holes))
                result.extend(polygons(geometry))
        print('GSHHG', resolution, level, len(result), flush=True)
    return result


def water_geometries(elements, excluded=()):
    """Assemble complete OSM multipolygons; reject broken rings instead of closing gaps."""
    parents = set()
    result = []
    for element in elements:
        if element['type'] != 'relation' or element.get('tags', {}).get('type') != 'multipolygon':
            continue
        parents.update(member['ref'] for member in element.get('members', []) if member['type'] == 'way')
        if element['id'] in excluded:
            continue
        rings = {'outer': [], 'inner': []}
        for member in element.get('members', []):
            if member['type'] != 'way':
                continue
            points = [(point['lon'], point['lat']) for point in member.get('geometry', [])
                      if point is not None and 'lon' in point and 'lat' in point]
            if len(points) < 2:
                raise ValueError(f'Incomplete water relation {element["id"]}')
            parents.add(member['ref'])
            rings['inner' if member.get('role') == 'inner' else 'outer'].append(LineString(points))
        assembled = {}
        for role, lines in rings.items():
            if not lines:
                assembled[role] = MultiPolygon([])
                continue
            geometry, cuts, dangles, invalid = polygonize_full(unary_union(lines))
            if not cuts.is_empty or not dangles.is_empty or not invalid.is_empty:
                raise ValueError(f'Broken {role} rings in water relation {element["id"]}')
            assembled[role] = unary_union(list(geometry.geoms))
        geometry = assembled['outer'].difference(assembled['inner'])
        if geometry.is_empty:
            raise ValueError(f'Empty water relation {element["id"]}')
        result.extend(polygons(geometry if geometry.is_valid else geometry.buffer(0)))
    for element in elements:
        if element['type'] != 'way' or element['id'] in parents:
            continue
        points = [(point['lon'], point['lat']) for point in element.get('geometry', [])
                  if point is not None and 'lon' in point and 'lat' in point]
        if len(points) >= 4 and points[0] == points[-1]:
            from shapely.geometry import Polygon
            geometry = Polygon(points)
            result.extend(polygons(geometry if geometry.is_valid else geometry.buffer(0)))
    return result


def coastal_water(water, land, coverage):
    """Keep sea-connected mapped water, including river mouths sharing the coastline boundary."""
    index = STRtree(land)
    prepared = [prep(part) for part in land]
    edge = coverage.boundary.buffer(0.000001)
    result = []
    for component in polygons(water):
        numbers = index.query(component)
        neighbours = [land[number] for number in numbers]
        if any(prepared[number].contains_properly(component) for number in numbers):
            continue
        surrounding = unary_union(neighbours)
        if (component.difference(surrounding).area > 0.000001 or
                component.boundary.intersection(surrounding.boundary).difference(edge).length > 0.00001):
            result.append(component)
    return unary_union(result)


def water_tiles(geometry):
    """Bound line-clipping work without changing mapped water geometry or creating corridors."""
    result = []
    for component in polygons(geometry):
        west, south, east, north = component.bounds
        prepared = prep(component)
        for x in range(math.floor(west / .025), math.floor(east / .025) + 1):
            for y in range(math.floor(south / .025), math.floor(north / .025) + 1):
                tile = box(x * .025, y * .025, (x + 1) * .025, (y + 1) * .025)
                if prepared.intersects(tile):
                    result.extend(polygons(component.intersection(tile)))
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--gshhg', type=Path, required=True)
    parser.add_argument('--osm-land', type=Path, required=True)
    parser.add_argument('--water-directory', type=Path, required=True)
    parser.add_argument('--ports', type=Path, required=True)
    parser.add_argument('--work', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    manifest = json.loads((HERE / 'sources.json').read_text())
    for path, expected in [(args.gshhg, manifest['gshhgSha256']), (args.osm_land, manifest['osmLandSha256'])]:
        if checksum(path) != expected:
            raise ValueError(f'Unrecognized source checksum: {path}')
    args.work.mkdir(parents=True, exist_ok=True)
    args.output.mkdir(parents=True, exist_ok=True)
    ports = json.loads(args.ports.read_text())['ports']
    detailed = unary_union([box(p['longitude'] - .75, p['latitude'] - .75,
                               p['longitude'] + .75, p['latitude'] + .75) for p in ports])
    full_coverage = shape(json.loads((HERE / 'osm-source-regions.geojson').read_text()))
    prepared_full, prepared_detail = prep(full_coverage), prep(detailed)
    with zipfile.ZipFile(args.gshhg) as archive:
        high = read_gshhg(archive, 'h', (2, 4, 1, 3, 5))
        base = [part for polygon in high for part in polygons(
            polygon.difference(detailed) if prepared_detail.intersects(polygon) else polygon)]
        base.extend(read_gshhg(archive, 'f', (2, 4, 1, 3), detailed))
    write_layer(args.output / 'Geography' / 'Land' / 'land-gshhg.wkb.gz', base)
    # Extract only known members: no archive-controlled filesystem paths.
    with zipfile.ZipFile(args.osm_land) as archive:
        for suffix in ('shp', 'shx', 'dbf'):
            with archive.open(f'land-polygons-split-4326/land_polygons.{suffix}') as source:
                with (args.work / f'land_polygons.{suffix}').open('wb') as target:
                    shutil.copyfileobj(source, target)
    land = []
    reader = shapefile.Reader(str(args.work / 'land_polygons'))
    for record in reader.iterShapeRecords():
        if not prepared_full.intersects(box(*record.shape.bbox)):
            continue
        geometry = shape(record.shape.__geo_interface__)
        if not geometry.is_valid:
            geometry = geometry.buffer(0)
        land.extend(polygons(geometry.intersection(full_coverage)))
    elements = {}
    for receipt in sorted(manifest['extracts'], key=lambda source: source['timestamp']):
        source = args.water_directory / receipt['file']
        query = HERE / 'queries' / source.with_suffix('.ql').name
        if checksum(source) != receipt['sha256'] or checksum(query) != receipt['querySha256']:
            raise ValueError(f'Water extract or query checksum mismatch: {source}')
        response = json.loads(source.read_bytes())
        if response.get('remark') or response['osm3s']['timestamp_osm_base'] != receipt['timestamp']:
            raise ValueError(f'Incomplete or unexpected snapshot: {source}')
        for element in response['elements']:
            elements[(element['type'], element['id'])] = element
    all_water = unary_union(water_geometries(elements.values(), {item['id'] for item in manifest['excludedWaterRelations']})).intersection(full_coverage)
    water = coastal_water(all_water, land, full_coverage)
    # Angular conservative margins (~5 m latitude), not inferred channel widths.
    water_margin = water.buffer(-0.00005)
    write_layer(args.output / 'Geography' / 'Water' / 'water-osm-approaches.wkb.gz', water_tiles(water_margin))


if __name__ == '__main__':
    main()
