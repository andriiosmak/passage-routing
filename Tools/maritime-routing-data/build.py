#!/usr/bin/env python3
"""Reproduce pinned offline routing assets; no downloads, API calls, or application/database access."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import sqlite3
import struct

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--network', type=Path, required=True)
parser.add_argument('--output', type=Path, required=True)
args = parser.parse_args()
for path, expected in [
    (args.network, '75ca6cc130b3748f568196a9caf62889e9f096ec358f65223b4095ac070be0e7'),
]:
    if hashlib.sha256(path.read_bytes()).hexdigest() != expected:
        raise SystemExit(f'Unrecognized source checksum: {path}')
features = []
with sqlite3.connect(f'{args.network.resolve().as_uri()}?mode=ro', uri=True) as database:
    for raw, passage in database.execute('SELECT geometry, pass FROM type ORDER BY fid'):
        envelope = (raw[3] >> 1) & 7
        offset = 8 + [0, 32, 48, 48, 64][envelope]
        endian = '<' if raw[offset] else '>'
        geometry_type, count = struct.unpack_from(endian + 'II', raw, offset + 1)
        if geometry_type != 2:
            raise SystemExit('Expected two-dimensional LineString WKB')
        coordinates = [list(struct.unpack_from(endian + 'dd', raw, offset + 9 + index * 16)) for index in range(count)]
        features.append(dict(type='Feature', properties={'pass': passage} if passage else {},
                             geometry=dict(type='LineString', coordinates=coordinates)))
assets = {
    'marnet-5km.geojson.gz': json.dumps(dict(type='FeatureCollection', features=features), separators=(',', ':')).encode(),
}
output = args.output / 'Graph'
output.mkdir(parents=True, exist_ok=True)
for name, data in assets.items():
    with (output / name).open('wb') as target:
        with gzip.GzipFile(filename='', mode='wb', fileobj=target, mtime=0) as compressed:
            compressed.write(data)
    print(name, hashlib.sha256((output / name).read_bytes()).hexdigest())
