# Offline maritime routing data

The 5 km Eurostat graph supplies shipping-network paths. GSHHG supplies global land
and full-resolution shore detail around the 100 audited port references. Current
OpenStreetMap water extracts refine the areas covered by successful queries;
sea-connected mapped rivers extend beyond the immediate lookup boxes. These are
reference routes and approximate distances, **not navigation charts**.

No routing-provider requests, GIS downloads, imports or tile requests occur during
route calculation. The API retains separate embedded GSHHG and OSM layers and
combines their spatial checks in memory. No provider allowance is consumed.

## File layout

- `Graph/` contains the shipping network, its ordered corrections and canal centrelines.
- `Geography/` contains the layer definitions and separate `Land/` and `Water/` assets.
- `Licenses/` holds upstream licence texts; `THIRD-PARTY-NOTICES.md` records attribution.
- `assets.json` indexes every runtime asset by its project-relative path. The country
  approach files in `Approaches/Data/` are included in the same inventory.
- Retained source geometries and provenance belong in `Tools/maritime-routing-data`.

## Pinned sources and licences

Retrieved 26 October 2026 (network retrieved 25 October):

- Eurostat searoute commit `88a2e568a8e0144d1f5a81c3931a7bc2bcce6901`,
  `modules/core/src/main/resources/marnet/marnet_plus_5km.gpkg`, EUPL-1.2.
  SHA256 `75ca6cc130b3748f568196a9caf62889e9f096ec358f65223b4095ac070be0e7`.
- [GSHHG 2.3.7](https://github.com/GenericMappingTools/gshhg-gmt/releases/tag/2.3.7),
  `gshhg-shp-2.3.7.zip`, released 15 June 2017, LGPL-3.0-or-later.
  SHA256 `8dbbe7e071e77e9e75f2d639239099ebca8d5c16d6a07df8169729d49f15cf41`.
  High resolution globally; full resolution within 0.75 degrees of the audited
  references. Land levels 1/3/5, subtracting parent-matched water levels 2/4;
  dateline-split parent IDs are preserved. Historical shorelines are not current
  verification or a guarantee of harbour clearance. Source notices, LGPL and GPL
  texts are included beside the assets.
- [OSM land polygons](https://osmdata.openstreetmap.de/data/land-polygons.html),
  `https://osmdata.openstreetmap.de/download/land-polygons-split-4326.zip`,
  Last-Modified 26 October 2026 03:42:23 GMT.
  SHA256 `84e76612d9fd7f15e0ee52ea956fbf7529a67576a175d1d5aa4021c9ddc20e24`.
- © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright), ODbL 1.0,
  water multipolygons and closed ways obtained through explicit offline Overpass
  queries. Snapshot timestamps, source endpoints, exact queries and response hashes
  are pinned in `Tools/maritime-routing-data/sources.json` and `queries/`.
  Failed/timed-out extracts are not used to replace the fallback shoreline.
  This is a bounded maintenance extract, not an application dependency on a public
  Overpass service. Land and river-water data are separate from map tiles.

`assets.json` records the bundled resource hashes and sizes, including the country
files under `Approaches/Data`. OSM derived layers
remain available under ODbL 1.0; preserve notices, attribution and access to the
layers/transformation method when distributing or publicly using their output.
No imagery or nautical charts are bundled. Natural Earth is no longer used.

The Spike Island shoreline in Cork Harbour uses the closed `natural=coastline`
[OpenStreetMap way 128067375, version 13](https://www.openstreetmap.org/way/128067375/history/13).
The [OSM API map extract](https://api.openstreetmap.org/api/0.6/map?bbox=-8.296,51.826,-8.276,51.840)
was retrieved on 10 December 2026. Its SHA-256 is
`d495e44658c965c2e87b42b2785a1a6aed94814afc5357933797ea36bb9a98f2`.
From that XML snapshot, resolve the way's node references in order into
(longitude, latitude) tuples, use the closed ring as a Shapely polygon
without simplification, and gzip its WKB with `mtime=0`.
This preserves the passage east of Spike Island for the Cobh cruise quay.
The Cobh harbour guide places the water endpoint just south of the cruise quay
with enough clearance for the strict coordinate router. The guide passes east
of Spike Island and is checked against the same land and clearance rules as
the rest of the route. The [Port of Cork approach plan](https://www.portofcork.ie/passageplans/)
corroborates the berth location and approach corridor.

The port-audit land layer uses the same OSM split land archive format with a newer
snapshot, dated 2026-12-06T12:00:00Z. Its source archive SHA256 is
`0d1d6cc09612e883ec61c7c6db5c75b5bca5222bfdcbc0aa418a32d998f34b91`.
The WKB layer retains the polygons within a 0.034° window around each observed
crossing, clipped to the 0.125° buffer of the photographed approaches. The
[crossing locations](../../../Tools/maritime-routing-data/port-audit-land-locations.json)
are in latitude, longitude order. Panama uses its separately traced channel geometry.

### Random port approaches, 18 December 2026

`land-random-port-approaches.wkb.gz` embeds scoped land from the same
2026-12-06 OSM split land archive. The [source regions](../../../Tools/maritime-routing-data/regions/random-port-approach-land-2026-12-18.geojson)
retain the intersections of the archived land with 0.027° buffers around
observed crossing segments and 0.035° buffers around land-based marker
positions where applicable. The normal and strict coastline checks both
load this resource. The port directory marker and its water anchor are
separate when a marker lies on land.

The Canaveral directory migration relocates the original seeded `USPCV`
position to the USACE main channel at `28.410001634, -80.61679249`.
The [NCF centreline features](../../../Tools/maritime-routing-data/regions/canaveral-channel-centreline.geojson)
are from the Florida East release 20261116. The existing harbour guide
lookup handles the corrected and historical coordinates.

Montréal's coarse network connection crossed land near the Lachine Rapids.
`montreal-seaway-centreline.geojson` replaces the two graph edges between
the preserved upstream and port-side vertices. It uses five OSM canal ways
through Saint-Lambert and Côte Sainte-Catherine locks and a downstream
connection constrained to Quebec GRHQ mapped water. The source features
and IDs are recorded in the GeoJSON. The source
[Montréal geography](../../../Tools/maritime-routing-data/regions/montreal-seaway-geography.geojson)
clips the GRHQ water to the corrected centreline and the terminal approach.
It also retains verified land along the old obstruction, the canal
embankments and the terminal waterfront. The land polygons use the
existing harbour-structure check to prevent older mapped water from
approving chords across the embankments.

Regenerate the resources from their pinned source geometries using
`Tools/maritime-routing-data/build_coast.py`:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PY'
import json
from pathlib import Path
from shapely.geometry import shape
from shapely.ops import unary_union
from build_coast import polygons, write_layer

regions = Path("Tools/maritime-routing-data/regions")
data = Path("Passage.Routing/Network/Data")
features = json.loads((regions / "random-port-approach-land-2026-12-18.geojson").read_text())["features"]
write_layer(data / "Geography/Land/land-random-port-approaches.wkb.gz",
            polygons(unary_union([shape(feature["geometry"]) for feature in features])))
features = json.loads((regions / "montreal-seaway-geography.geojson").read_text())["features"]
for feature in features:
    layer = feature["properties"]["layer"]
    write_layer(data / "Geography" / layer.capitalize() / f"{layer}-montreal-seaway.wkb.gz", polygons(shape(feature["geometry"])))
PY
```

The [audit report](../../../docs/routing/random-port-approaches-2026-12-18/README.md)
records the frozen coordinates, external references, route geometries and
independent coastline overlays.

### Stockholm Stadsgården approach

The original Stockholm seed point was inland. The harbour approach follows
the eastern fairways to Stadsgården, using the berth position published in
[Swedish Maritime Administration notice 20145](https://ufs.sjofartsverket.se/en/Current/NoticeDetails?from=search&notice=20145).
The correction uses [Trafikverket fairways 540, 541 and 535](../../../Tools/maritime-routing-data/regions/stockholm-fairways.geojson)
and the archived 2026-12-06 OSM coastline. A water-confined path through the
fairway areas joins the existing offshore Eurostat graph at
`59.197, 19.1635`. The source guide and metadata are retained in
`Tools/maritime-routing-data/regions/stockholm-approach-centreline.geojson`; its coordinates are embedded through
`Approaches/Data/se.json`. The guide is shared by the historical
directory coordinate and the corrected water reference.

`land-stockholm-approach.wkb.gz` retains actual OSM islands and shorelines
in the local approach windows. `land-stockholm-base.wkb.gz` retains the
historical GSHHG land within `18.08, 59.17, 19.19, 59.47` except for the
independently verified OSM sea-water polygons. The runtime replaces only the
historic land inside this rectangle. Both ordinary and strict geography use
the corrected base and the existing land intersection predicates.

The [Stockholm coastline source](../../../Tools/maritime-routing-data/regions/stockholm-approach-geography.geojson)
contains the derived land and connected-water geometry used for the offline
replacement. Regenerate the two local land resources with the existing
WKB writer:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PY'
import json
from pathlib import Path
from shapely import make_valid
from shapely.geometry import box, shape
from shapely.ops import unary_union
from build_coast import polygons, read_layer, write_layer

data = Path("Passage.Routing/Network/Data")
source = Path("Tools/maritime-routing-data/regions/stockholm-approach-geography.geojson")
geometry = json.loads(source.read_text())
layers = {f["properties"]["layer"]: shape(f["geometry"]) for f in geometry["features"]}
write_layer(data / "Geography/Land/land-stockholm-approach.wkb.gz", polygons(layers["land"]))
window = box(*geometry["baseCorrection"]["replacementBoundsWestSouthEastNorth"])
historical = read_layer(data / "Geography/Land/land-gshhg.wkb.gz")
local = unary_union([
    (p if p.is_valid else make_valid(p)).intersection(window)
    for p in polygons(historical) if p.envelope.intersects(window)
])
write_layer(data / "Geography/Land/land-stockholm-base.wkb.gz", polygons(local.difference(layers["water"])))
PY
```

The [Stockholm follow-up](../../../docs/routing/random-port-approaches-2026-12-18/stockholm-follow-up/README.md)
records the rerun and independent evidence.

### Additional eight port approaches, 18–19 December 2026

`land-random-port-approaches-8.wkb.gz` contains scoped OSM shoreline and
harbour structures at Ibiza, Rhodes, Cádiz, Recife and Papeete. The source
[coastal regions](../../../Tools/maritime-routing-data/regions/random-port-approach-land-8-2026-12-18.geojson)
were clipped around the verified approach and the observed historic coastline
intersections. Their port guides use the existing `HarbourApproaches` lookup.

`Tools/maritime-routing-data/regions/random-port-river-approaches.geojson` retains the source port-to-marine-network
approaches for Tilbury, New Orleans and Manaus. The runtime copies of these
coordinates are in `Approaches/Data/gb.json`, `us.json` and `br.json`. Tilbury uses the Environment
Agency WFD Thames Middle and Lower water polygons. New Orleans uses the USACE
Mississippi and Southwest Pass channel areas supplemented by USGS NHDPlus HR
river polygons. Manaus uses ANA named water polygons, ANTAQ navigation lines,
INPE mapped water where the ANA polygons do not meet, and the existing
GSHHG/OSM sea geography. Its final northern estuary line follows ANTAQ features
571, 526 and 439. These are source-constrained harbour and river guides shared
by all named voyages to/from the respective port.

The [river source geography](../../../Tools/maritime-routing-data/regions/random-port-river-geography-2026-12-18.geojson)
retains actual mapped water and non-water within the bounded guide windows.
The ordinary coast model loads the water polygons; both ordinary and strict
land checks load the local non-water polygons as harbour structures. The
strict coordinate clearance predicate remains unchanged. The source data
and their licences are recorded in the third-party notices and the audit manifest.

Regenerate the three local WKB resources from the retained source polygons:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PY2'
import json
from pathlib import Path
from shapely.geometry import shape
from shapely.ops import unary_union
from build_coast import polygons, write_layer
regions = Path("Tools/maritime-routing-data/regions")
data = Path("Passage.Routing/Network/Data")
coast = json.loads((regions / "random-port-approach-land-8-2026-12-18.geojson").read_text())["features"]
write_layer(data / "Geography/Land/land-random-port-approaches-8.wkb.gz",
            polygons(unary_union([shape(feature["geometry"]) for feature in coast])))
rivers = json.loads((regions / "random-port-river-geography-2026-12-18.geojson").read_text())["features"]
for layer in ("land", "water"):
    geometry = unary_union([shape(f["geometry"]) for f in rivers if f["properties"]["layer"] == layer])
    write_layer(data / "Geography" / layer.capitalize() / f"{layer}-random-port-rivers.wkb.gz", polygons(geometry))
PY2
```

The [eight-port audit](../../../docs/routing/random-port-approaches-8-2026-12-18/README.md)
records the frozen routes, external reference layers and before/after evidence.

The Tsumekizaki layer adds Tsumeki Island and two detached rocks off Izu. The
[source rings](../../../Tools/maritime-routing-data/regions/tsumekizaki-land.geojson)
retain the OSM way IDs, versions, source request and XML hash. Use the existing
coast builder's WKB writer to reproduce the embedded layer from the repository root.

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PY'
import json
from pathlib import Path
from shapely.geometry import shape
from shapely.ops import unary_union
from build_coast import polygons, write_layer

source = Path("Tools/maritime-routing-data/regions/tsumekizaki-land.geojson")
features = json.loads(source.read_text())["features"]
land = unary_union([shape(feature["geometry"]) for feature in features])
write_layer(Path("Passage.Routing/Network/Data/Geography/Land/land-tsumekizaki-osm.wkb.gz"), polygons(land))
PY
```

The Amatique Bay correction replaces one offshore edge at runtime while
preserving both Eurostat junctions. The new leg passes south of the Sapodilla
Cayes. The Puerto Barrios harbour guide uses the entrance channel and passes
west of the charted shoal near Punta de Manabique. The
[follow-up audit](../../../docs/routing/satellite-audit-2026-12-13/follow-up/README.md)
records the NOAA ENC and relief-grid sources and the resulting polylines.

### New Zealand port approaches

The [frozen land polygons](../../../Tools/maritime-routing-data/regions/new-zealand-approach-land.geojson)
retain the reviewed shoreline in bounded windows around the affected approaches.
Each feature identifies its port, source, and clip extent. The OSM source is the
2026-12-06 split land archive described above. The LINZ source is the
[Topo50 coastlines and islands layer](https://data.linz.govt.nz/layer/51153-nz-coastlines-and-islands-polygons-topo-150k/).

The [frozen water polygons](../../../Tools/maritime-routing-data/regions/new-zealand-approach-water.geojson)
retain water mapped by both coastlines at Lyttelton, Nelson, New Plymouth, Opua
and Whangaroa, with a 0.000055° buffer off the mapped shore. At Greymouth,
Westport and Whanganui the water layer joins the
[LINZ river polygons](https://data.linz.govt.nz/layer/50328-nz-river-polygons-topo-150k/)
to the common coastal water and insets the result by 0.000035°. These layers
correct shoreline topology in small windows. The river approaches use the
separate physical entrance controls documented in the audit.

`land-new-zealand-approaches.wkb.gz` is embedded in the normal and strict land
layers. `water-new-zealand-approaches.wkb.gz` participates in the existing mapped
water predicate for port routes. Exact coordinate validation still uses
`StrictGeography`. `Approaches/Data/nz.json` provides the local berth, entrance,
and graph attachment controls through the common country approach catalogue.
The loader also adds the Northland connection from water off Whangaroa to the
existing offshore junction north of Cape Reinga. The embedded Eurostat graph
asset is unchanged.

Regenerate the two embedded resources from the repository root with the existing
coast builder's WKB writer:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PY'
import json
from pathlib import Path
from shapely.geometry import shape
from shapely.ops import unary_union
from build_coast import polygons, write_layer

for layer in ("land", "water"):
    source = Path(f"Tools/maritime-routing-data/regions/new-zealand-approach-{layer}.geojson")
    polygons_by_port = [shape(feature["geometry"]) for feature in json.loads(source.read_text())["features"]]
    write_layer(Path(f"Passage.Routing/Network/Data/Geography/{layer.capitalize()}/{layer}-new-zealand-approaches.wkb.gz"),
                polygons(unary_union(polygons_by_port)))
PY
```

The [audit report](../../../docs/routing/new-zealand-audit-2026-12-13/README.md)
links the route evidence and source receipts.

The December 21 recheck also retains a complete detailed coastline window for
optional offshore smoothing and clearance. The source is the [independent reference
land geometry](../../../docs/routing/new-zealand-approach-smoothing-2026-12-21/independent-reference-land.wkb.gz),
which uses the pinned OSM archive and mapped LINZ river water, with the Buller River
entrance checked against LINZ coastline and river polygons. The region is declared in
`Geography/geographic-layers.json`. The reference is consulted by the optional shortcut
validator. Four additional scoped OSM land clips are part of the ordinary and strict
land layers, and the regional graph correction file supplies shared offshore junctions
around Northland, Cook Strait, Foveaux Strait, Golden Bay, and the South Island coasts.
The embedded base graph remains unchanged.

Regenerate the shortcut reference using the existing WKB writer:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PYCOAST'
from pathlib import Path
from build_coast import read_layer, polygons, write_layer

source = Path("docs/routing/new-zealand-approach-smoothing-2026-12-21/independent-reference-land.wkb.gz")
write_layer(Path("Passage.Routing/Network/Data/Geography/Land/land-new-zealand-shortcut-reference.wkb.gz"),
            polygons(read_layer(source)))
PYCOAST
```

After regenerating routing assets, synchronize their entries in `assets.json` and run
`python3 Passage.Routing/Network/Data/verify-assets.py`. The [recheck report](../../../docs/routing/new-zealand-approach-smoothing-2026-12-21/README.md)
contains the routes, coordinate changes, and independent geometry results.

### Auckland, Brisbane and Riga voyage regressions

The Auckland review adds two shoreline clips for Motukorea and Motuihe to the
existing New Zealand land source. The
[Brisbane land extract](../../../Tools/maritime-routing-data/regions/brisbane-approach-land.geojson)
adds missing shoreline around the Brisbane River wharves and Fisherman
Islands. Both use the same December 6 OSM land snapshot and are loaded in the
ordinary and strict land validators. The Brisbane guide joins the west-side
river approach to the shipping channels through Moreton Bay.

The [Riga water extract](../../../Tools/maritime-routing-data/regions/riga-approach-water.geojson)
records the mapped Daugava and its shipping fairway. It uses the union of three
OSM water ways and the Daugava relation with its islands removed from that
water area. The union is clipped to the river approach, inset by 0.000035° from
the source boundaries and clipped to a 0.003° band along the harbour controls.
Its metadata records OSM IDs, revisions, extent and source hashes. The existing
mapped-water predicate uses the separate Riga layer for named-port routes.

Regenerate the Brisbane and Riga resources with the same WKB writer:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PY'
import json
from pathlib import Path
from shapely.geometry import shape
from build_coast import polygons, write_layer

for source_name, asset in (
    ("brisbane-approach-land", "land-brisbane-osm.wkb.gz"),
    ("riga-approach-water", "water-riga-osm.wkb.gz"),
):
    source = Path(f"Tools/maritime-routing-data/regions/{source_name}.geojson")
    features = json.loads(source.read_text())["features"]
    parts = [part for feature in features for part in polygons(shape(feature["geometry"]))]
    write_layer(Path("Passage.Routing/Network/Data/Geography") / asset.split("-")[0].capitalize() / asset, parts)
PY
```

## Reproduction

Use controlled local copies of the pinned archives and cached JSON responses.
There is deliberately no automatic download of an unpinned latest snapshot.
Retain the input archives/extracts with the release artefacts: the land download
URL changes over time, and an Overpass retry may return a different snapshot.

```sh
python3 -m venv /tmp/routing-data-venv
/tmp/routing-data-venv/bin/pip install -r Tools/maritime-routing-data/requirements.txt
/tmp/routing-data-venv/bin/python Tools/maritime-routing-data/build.py \
  --network /path/to/pinned/marnet_plus_5km.gpkg --output /tmp/rebuilt-routing-data
/tmp/routing-data-venv/bin/python Tools/maritime-routing-data/build_coast.py \
  --gshhg /path/to/pinned/gshhg-shp-2.3.7.zip \
  --osm-land /path/to/pinned/land-polygons-split-4326.zip \
  --water-directory /path/to/pinned/water-responses \
  --ports Passage.Routing.Tests/Fixtures/busy-ports-100.json \
  --work /tmp/coast-build-work --output /tmp/rebuilt-routing-data
/tmp/routing-data-venv/bin/python -m unittest discover \
  -s Tools/maritime-routing-data -p 'test_*.py'
```

The October OSM land archive identifies sea-connected water during compilation.
The December extract supplies the additional port-audit land patches at runtime.

Hashes are validated before use. The builder assembles complete outer/inner water
rings, preserves islands, deduplicates relation member ways, and rejects broken
rings. One self-retracing source relation, 21387793, is explicitly excluded together
with its member ways; the receipt explains why. It is not repaired with an invented
closing edge. Unknown malformed relations fail the build.

The mapped-water override
retains coastal-connected components, including river mouths sharing an actual
shoreline boundary. Port anchoring ignores isolated interior pond boundaries. Conservative
water margins are 0.00005 degrees.
These are angular tolerances, not claims of uniform metre accuracy. Water is split
into 0.025-degree tiles without changing its union, bounding runtime line-clipping
work. Python/Shapely/pyshp are maintenance-only dependencies. The .NET runtime uses
NetTopologySuite 2.6.0, BSD-3-Clause.

## Generation and limitations

Every solid network chord, local grid edge and shortening shortcut must clear the
indexed land/water layers. Local grids refine from 0.01 to 0.0025, 0.0005 and 0.0001
degrees, adjusted for latitude, with bounded work and cancellation. The finest grid
uses a goal-directed heuristic within the budget and can retry from the opposite
anchor; it does not promise an exact shortest harbour path. The shipping graph's
existing Arctic restrictions remain unchanged.

Some directory coordinates identify a quay, city centre or inland location rather
than water. Their original coordinates are retained as `isPortReference` points.
Their schematic terminal links are retained internally, omitted from public route/journey points and PassageAdmin lines, excluded from maritime
distance, and **not verified navigable approaches**. Mapped water is used to find a
nearby water anchor; selected coordinates already on water remain exact.

The fallback mask retains corridors only for network passages explicitly named
Suez, Panama and Kiel, because historical global polygons omit those
channels. Corinth uses mapped banks and the canal axis in place of the coarse
network chord. These
exceptions are not a chart-level validation of canal banks. No draught, bridge,
lock, tide, traffic, obstruction or current closure model is implemented. Incomplete
shore data or the bounded search can return unavailable rather than an unchecked
straight line. A GIS intersection check is not navigation certification.

## Reproducible 100-port audit

The frozen fixture selects 100 distinct existing directory references using
[Lloyd's List One Hundred Container Ports 2026](https://www.lloydslist.com/one-hundred-container-ports-2026)
(2025 throughput) as a busy-port sampling frame. Ranked port groups are represented
by available constituent terminals. Dongguan is absent from the directory; an
additional Shenzhen terminal is explicitly marked instead. This is **not** an exact
one-to-one reproduction of the ranking or a claim to rank all ports by popularity.

```sh
# Historical commands require the external RouteAudit checkout.
# Current directional checks use bash scripts/test-group.sh ports after a Release build.
dotnet run --project Tools/RouteAudit -c Release -- \
  Passage.Routing.Tests/Fixtures/busy-ports-100.json \
  /tmp/port-audit.json
# Optional UN/LOCODE arguments restrict diagnostic reruns.
/tmp/routing-data-venv/bin/python Tools/RouteAudit/render.py \
  /tmp/port-audit.json Passage.Routing/Network/Data \
  /tmp/port-audit.html
```

Both arrival and departure approaches to an offshore graph point are checked.
Reports separate passed water endpoints, on-land references needing review, and
failures; failures are never counted as cleared routes. Every solid segment is
checked and exact reference endpoints retained. This samples approaches, not all
possible pairs of the 100 ports. The self-contained report uses local vector layers,
not public tile downloads. This tooling never writes accounts, vessels or voyages.

## Stored routes and rollback

PassageApi writes generator version **11** and can still read valid versions **5** through **10**
routes. Saved-route GET stays read-only. A route that cannot be read returns
`ROUTE_NOT_CALCULATED` until an explicit repair or an ordinary route-changing save.
Metadata edits do not recalculate routes.
Coordinate routes also record a strict validation version. The repair tool includes
stale coordinate versions even when their generator version is already current,
and recalculates them with the same strict checks used by voyage preview and save.

Back up the database, review a dry run, then apply explicitly:

```sh
# Supply the connection through the existing secure environment.
dotnet run --project Tools/RouteRepair -- --all-outdated --dry-run
dotnet run --project Tools/RouteRepair -- --voyage VOYAGE_UUID --dry-run
dotnet run --project Tools/RouteRepair -- --voyage VOYAGE_UUID --apply
dotnet run --project Tools/RouteRepair -- --all-outdated --apply
```

The tool defaults to dry-run, pages IDs in batches of 50, and locks/replaces one
voyage's derived data transactionally. Matching stop IDs/observations are preserved;
owner, vessel, dates, notes and business timestamps stay unchanged. Mismatching or
multi-stop histories are skipped for review. Failed calculations retain old data.
Cancellation rolls back the current voyage; completed per-voyage repairs remain
committed. No production repair/deployment is authorized by local verification.
Rollback code/data together from a backup; never relabel versions manually. No
schema migration is required.

## Strict coordinate validation

GPS-involving voyages use a separate `StrictGeography` index over the
`land-gshhg.wkb.gz` asset and the pinned Sydney land correction. It does not inherit canal-corridor subtraction, OSM water
overrides, or port anchoring. Policy `gshhg-2.3.7-hf-8ce65e53-sydney-adaptive-bank-clearance-v4` rejects
polygon interiors, boundaries, and coverage beyond 80 degrees latitude. Every route
segment has a 25 m clearance floor. When a local cross-section finds opposing
banks, the route needs at least one quarter of the measured width at that sample.
The 1 km review band is used for conservative directory and route hint placement.
These distances describe product policy, not a source-error bound. Full candidate
segments and exact coordinate endpoints must clear this model; only explicitly
flagged directory-port terminal links can be exceptions. See [the contract, data
evaluation and limitations](../../../docs/coordinate-voyage-endpoints.md).
Update the policy/data version whenever this asset or classification behavior
changes; never retain a strict stamp for replacement geometry from legacy writers.

Generator 4 bounds shortcut lookahead to 64 grid vertices, tries both grid anchors
at each spacing, and retries failed on-land directory approaches using the global
shoreline anchor when nearby mapped water has no checked path. Every returned water
segment is still checked; a replacement directory connector remains schematic and
is flagged/excluded from distance. Coordinate endpoints cannot use this fallback.

## Sydney CBD correction (generator 5)

`land-sydney-osm.wkb.gz` restores land omitted by GSHHG around Barangaroo,
Millers Point and the CBD. It covers longitude 151.18–151.24, latitude
-33.88–-33.84, using the pinned OSM land archive minus the separately pinned
OSM harbour-water geometry. Harbour water is preserved; the correction supplies
land absent from the historical coastline instead of imposing route waypoints.
It is included in both ordinary coastline checks and strict coordinate geography.
The strict policy version includes its hash, and generator 5 invalidates old
saved geometry. Licence and attribution are the existing OSM ODbL notices.

Reproduce from the controlled source files with the GIS maintenance environment:

```sh
python Tools/maritime-routing-data/build_sydney_land.py \
  --osm-land /path/to/pinned/land-polygons-split-4326.zip \
  --water Passage.Routing/Network/Data/Geography/Water/water-osm-approaches.wkb.gz \
  --output /tmp/land-sydney-osm.wkb.gz
```

Sydney regression controls are independent interior CBD locations and the actual
previously returned crossing segment, not only clearance against this asset.

## Bradleys Head correction (generator 7)

`land-bradleys-head-osm.wkb.gz` adds the Bradleys Head and adjacent foreshore
in longitude 151.232–151.260, latitude −33.861–−33.836. It uses the same pinned
26 October 2026 OSM land and approach-water inputs and ODbL attribution as the
existing Sydney correction. To reproduce, run the Sydney script above with
`--bradleys-head` and a separate output path. Both ordinary and strict geography
load the addition. NSW Spatial Services hydrography is used separately for
independent testing and is not packaged with the production library.

### Sydney Heads follow-up (generator 26)

`land-sydney-heads.wkb.gz` protects the confirmed South Head mainland tip and
the adjacent mapped rock. The [reviewed vector source](../../../Tools/maritime-routing-data/regions/sydney-heads-land.geojson)
uses the archived OSM land and NSW Spatial Services HydroArea 1164638, clipped
to the mainland side of the official Coastline 268 tip, plus the closed
Coastline 270 rock ring. This supplies land to the ordinary structure and
strict geography checks without closing the harbour entrance. The independent
NSW water and coastline evidence and the Auckland–Sydney before/after geometry
are retained in the [December 21 clearance recheck](../../../docs/routing/open-sea-clearance-2026-12-21/README.md).

Regenerate using the existing coast builder:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PYCOAST'
import json
from pathlib import Path
from shapely.geometry import shape
from shapely.ops import unary_union
from build_coast import polygons, write_layer

source = Path("Tools/maritime-routing-data/regions/sydney-heads-land.geojson")
land = unary_union([shape(feature["geometry"]) for feature in json.loads(source.read_text())["features"]])
write_layer(Path("Passage.Routing/Network/Data/Geography/Land/land-sydney-heads.wkb.gz"), polygons(land))
PYCOAST
```

Synchronize `assets.json` and run `python3 Passage.Routing/Network/Data/verify-assets.py`.

### Sydney Harbour mixed GPS correction (generator 28)

Sydney's directory water endpoint was falsely classified as land by GSHHG.
The existing harbour-water layer allowed named-port routing, while strict GPS
involving routes rejected the same endpoint. The verified NSW HydroArea window
151.17–151.31, −33.89–−33.81 supplies a scoped base land replacement. Only
independently mapped harbour water is removed from the historic base land.
The archived OSM land in the same window, minus the official NSW water, supplies
confirmed shoreline obstructions as a structure layer. The existing CBD,
Bradleys Head and Sydney Heads land corrections remain active. Both assets are
shared by ordinary and strict routing; strict bank separation checks are retained.

Regenerate the assets from the reviewed vector sources with the existing builder:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PYCOAST'
import json
from pathlib import Path
from shapely.geometry import shape
from shapely.ops import unary_union
from build_coast import polygons, write_layer

for name in ["base", "confirmed"]:
    source = Path(f"Tools/maritime-routing-data/regions/sydney-harbour-{name}-land.geojson")
    land = unary_union([shape(feature["geometry"]) for feature in json.loads(source.read_text())["features"]])
    write_layer(Path(f"Passage.Routing/Network/Data/Geography/Land/land-sydney-harbour-{name}.wkb.gz"), polygons(land))
PYCOAST
```

The optional shortcut validator also loads complete archived OSM coastline in the
Sydney coastal and Cairns coastal windows. Sydney's reference subtracts official
NSW water only within the previously verified harbour window. These reference
layers are used to corroborate alternative geometry without altering the base
land mask or weakening strict checks. Regenerate them from their pinned sources:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PYCOAST'
import json
from pathlib import Path
from shapely.geometry import shape
from shapely.ops import unary_union
from build_coast import polygons, write_layer

for region in ["sydney", "cairns"]:
    source = Path(f"Tools/maritime-routing-data/regions/{region}-shortcut-reference.geojson")
    land = unary_union([shape(feature["geometry"]) for feature in json.loads(source.read_text())["features"]])
    write_layer(Path(f"Passage.Routing/Network/Data/Geography/Land/land-{region}-shortcut-reference.wkb.gz"), polygons(land))
PYCOAST
```

Source provenance and route evidence are in the [Sydney GPS audit](../../../docs/routing/sydney-gps-approach-recheck-2026-12-21/README.md).
Synchronize `assets.json` and run the asset verifier after regeneration.

Generator 7 also permits bounded, water-checked shortcuts across backtracking in
ordinary port approaches while preserving port reference links and named approach
guides. Historical versions 5 and 6 remain readable. Use the existing dry-run
repair workflow for stale routes and review the proposed updates before applying.

`land-rangitoto-osm.wkb.gz` adds the land within longitude 174.820–174.930,
latitude −36.810–−36.700 around Rangitoto and adjacent Motutapu. Build it with
the same pinned inputs using `--rangitoto`. It preserves the existing Rangitoto
Channel guide and is independently screened against Auckland Council coastline
geometry. © OpenStreetMap contributors, ODbL 1.0.

Generator 8 retains checked harbour geometry when repairing mixed port and
coordinate routes. Editing and saving an older voyage recalculates its route.

### Satellite audit corrections

The Nanjing approach uses the downstream main branch of [OpenStreetMap relation 9392345](https://www.openstreetmap.org/relation/9392345), as returned by Nominatim on 7 December 2026. The bundled point sequence runs from the water near the directory port to the estuary and was simplified with a 0.0012° tolerance. The correction adds a 0.00015° buffer along this line to fill gaps in the legacy shoreline.

The Gatun replacement follows [OpenStreetMap way 516778212](https://www.openstreetmap.org/way/516778212) at the Atlantic locks and the water bends observed in the 7 December satellite audit. It uses the original maritime graph junctions where the replacement begins and ends. A 0.00015° buffer follows this replacement. The replacement continues through the Culebra Cut and Pacific approach to Balboa.

### Amsterdam, Jacksonville and Kiel approaches

Amsterdam uses the Rijkswaterstaat waterway centreline from the passenger waterfront through the IJmuiden sea lock. The TOP10NL water layer retains the intersected canal and lock polygons, omits drying areas, and clips the result to the approach. The local shape is used by ordinary port routing. Exact GPS voyages still need strict terminal connectivity. [TOP10NL source and license](https://api.pdok.nl/kadaster/brt-top10nl/ogc/v1?f=html) · [Rijkswaterstaat waterway network](https://data.overheid.nl/dataset/451c1e14-2ce3-4432-87fd-4bcfaa683a90)

Jacksonville uses the main St. Johns River centreline and water from the U.S. Army Corps of Engineers National Channel Framework. The water layer is clipped to a 0.001° band around the official centreline. [USACE data](https://www.arcgis.com/home/item.html?id=9227967a2748410983352b501c0c7b39)

Kiel uses the Ostseekai inner-fjord approach and two clipped OSM shoreline areas. The bundled loader replaces the old Kiel Canal chord with the mapped centreline, retains both original network junctions, and uses a narrow canal corridor. It moves an outer-fjord junction clear of Friedrichsort and removes the cross-land graph link on Møn, using the existing eastern Baltic connections. [Kiel terminal chart](https://www.portofkiel.com/files/pok/Downloads/Hafenskizzen/Ostseekai.pdf) · [Kiel Canal centreline source](https://www.openstreetmap.org/relation/407981)

Regenerate the embedded WKB layers with the existing coast builder.

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PY'
import json
from pathlib import Path
from shapely.geometry import shape
from shapely.ops import unary_union
from build_coast import polygons, write_layer

sources = Path("Tools/maritime-routing-data/regions")
assets = Path("Passage.Routing/Network/Data")
for name, output in (
    ("amsterdam-approach-water", "water-amsterdam-pdok.wkb.gz"),
    ("jacksonville-approach-water", "water-jacksonville-usace.wkb.gz"),
    ("kiel-fjord-land", "land-kiel-fjord-osm.wkb.gz"),
):
    document = json.loads((sources / f"{name}.geojson").read_text())
    parts = [shape(feature["geometry"]) for feature in document["features"]]
    geometry = parts[0] if len(parts) == 1 else unary_union(parts)
    write_layer(assets / "Geography" / output.split("-")[0].capitalize() / output, polygons(geometry))
PY
```

The centreline is embedded directly from `Passage.Routing/Network/Data/Graph/kiel-canal-centreline.geojson`. [Failure replays and overlays](../../../docs/routing/random-route-risk-2026-12-13/priority-fixes/README.md)

### Ukrainian port approaches (generator 22)

The Ukrainian directory aliases and guide coordinates live in
`Passage.Routing/Approaches/Data/ua.json`. The guide for Reni and Izmail shares
one historical Danube waterway. The Mykolaiv, Olvia and Kherson guides follow
mapped historical shipping channels. The source coast and water features are
from the retained 6 December 2026 OSM split coastline and bounded OpenStreetMap
water and fairway relations retrieved on 20 December 2026. © OpenStreetMap
contributors, ODbL 1.0. These are static historical route geometries.

The [coastal source](../../../Tools/maritime-routing-data/regions/ukraine-coastal-approaches-2026-12-20.geojson)
and [river source](../../../Tools/maritime-routing-data/regions/ukraine-river-approaches-2026-12-20.geojson)
retain the derived geographic features with the source and clipping roles. The
solid-land assets apply to both coastline policies. The bounded mapped-water
assets apply to ordinary named-port routing. Strict exact-coordinate checks
continue to use the strict geography policy. The Sulina graph correction removes
three coarse river-to-sea connections crossing archived solid land and reconnects
the existing river vertices through OSM waterway 13790509 and its mapped sea
outlet. The historical Sulina port alias is stored in `Approaches/Data/ro.json`.
The historical Ust-Dunaisk marine basin is identified by the published port
position and regional port authority description. Its guide remains within
connected archived water around the coastal spit.

To regenerate the four WKB files from the retained local source features:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PY'
import json
from pathlib import Path
from shapely.geometry import shape
from shapely.ops import unary_union
from build_coast import polygons, write_layer

sources = Path("Tools/maritime-routing-data/regions")
assets = Path("Passage.Routing/Network/Data/Geography")
for approach in ("coastal", "river"):
    document = json.loads((sources / f"ukraine-{approach}-approaches-2026-12-20.geojson").read_text())
    for role in ("land", "water"):
        geometries = [shape(feature["geometry"]) for feature in document["features"]
                      if feature["properties"]["role"] == role]
        output = assets / role.capitalize() / f"{role}-ukraine-{approach}-approaches.wkb.gz"
        write_layer(output, polygons(unary_union(geometries)))
PY
```

The [audit report and evidence](../../../docs/routing/ukraine-ports-audit-2026-12-20/README.md)
include the source relation IDs and retrieval hashes, frozen directory positions,
route geometry, independent geographic overlays and regression results.

### Australian coastal and river approach corrections (generator 29)

The Australian approach catalogue includes the Wallaroo grain jetty, Port Pirie
pilot passage, Burnett River sugar-terminal approach at Bundaberg, the mapped
Tamar River at Launceston, and the Ardrossan Viterra jetty. Historical directory
coordinates remain aliases. The Australian port migration aligns the directory
markers with the new harbour anchors. Shared offshore network connections
serve the Spencer Gulf, Gulf St Vincent, Hervey Bay, Tamar River and Banks Strait. The Banks Strait land asset retains previously omitted islands and the new graph line follows independently checked coastal water.

The Port Pirie, Burnett River and Tamar base land replacements correct locally
demonstrated false land. They preserve the independently mapped shoreline and
use the existing runtime land replacement mechanism. Port Pirie's guide uses
published Flinders Ports pilot passage coordinates. Bundaberg uses OSM relation
1109603 and river way 362359928, corroborated by the MSQ pilotage plan.
Launceston uses OSM River Tamar way 29169708 and the MAST boating guide for
estuary context. The archived OSM split coastline is from 2026-12-06.

The three derived geographic source documents are retained in
`Tools/maritime-routing-data/regions/`. Regenerate their embedded WKB resources
with the existing WKB builder:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PYCOAST'
import json
from pathlib import Path
from shapely.geometry import shape
from shapely.ops import unary_union
from build_coast import polygons, write_layer

for region in ("port-pirie", "bundaberg", "tamar"):
    source = Path(f"Tools/maritime-routing-data/regions/{region}-base-land.geojson")
    land = unary_union([shape(feature["geometry"]) for feature in json.loads(source.read_text())["features"]])
    write_layer(Path(f"Passage.Routing/Network/Data/Geography/Land/land-{region}-base.wkb.gz"), polygons(land))

source = Path("Tools/maritime-routing-data/regions/banks-strait-land.geojson")
land = unary_union([shape(feature["geometry"]) for feature in json.loads(source.read_text())["features"]])
write_layer(Path("Passage.Routing/Network/Data/Geography/Land/land-banks-strait.wkb.gz"), polygons(land))
PYCOAST
```

See the [Australian and New Zealand recheck](../../../docs/routing/au-nz-recheck-2026-12-21/README.md)
for the source links, route results, and known limitations. The source polygon
geometries are used for geographic trip estimates and do not model current
depths, tides or temporary navigation restrictions.

### Adaptive offshore clearance reference windows

Generator 30 enables the bounded offshore search and clearance-preserving
shortening in the independently reviewed Baltic and Bahamas windows. The
archived OSM split WGS84 coastline (2026-12-06, SHA-256
`48cda78f3aad9d4d5ada5a3b381cd8def1716a152bf3686adceb8f7f4c1779ae`)
was clipped to the declared rectangular bounds, repaired where necessary and
united into regional polygons. These are reference layers for optional routing
improvement. They use the same existing land validation checks in production.
OSM data is licensed under ODbL 1.0.

Regenerate the two embedded resources from the checked-in geometry:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PYCOAST'
import json
from pathlib import Path
from shapely.geometry import shape
from build_coast import polygons, write_layer

for region in ["baltic-offshore", "bahamas-offshore"]:
    source = Path(f"Tools/maritime-routing-data/regions/{region}-shortcut-reference.geojson")
    land = shape(json.loads(source.read_text()))
    write_layer(Path(f"Passage.Routing/Network/Data/Geography/Land/land-{region}-shortcut-reference.wkb.gz"), polygons(land))
PYCOAST
```

Synchronize `assets.json` and run the asset verifier after regeneration. See
the [route audit](../../../docs/routing/adaptive-offshore-clearance-2026-12-22/README.md)
for before/after geometry and clearance measurements.

### Amazon, St Lawrence, Cape Cod, East River and Manukau (2026-12-23)

The five local base-land replacements in `Geography/geographic-layers.json`
are embedded as WKB and generated from the corresponding `*-base-land.geojson`
files under `Tools/maritime-routing-data/regions/`. The two river corrections
retain the base land outside the locally mapped water corridors. Cape Cod and
New York use the archived OSM land polygon geometry inside their windows.
Manukau uses the historical LINZ non-drying depth area polygons and the
archived OSM shoreline inside the bounded approach corridor. This dataset
represents the historical channel, including the shifting entrance bar.

The `br.json` shared waterway supports branch terminals that join a declared
mainstem waypoint. The Canadian, Cape Cod and East River graph corrections
join their original network connections. A New York waterfront branch and an
independently checked western North Atlantic offshore link retain both the
East River and the established southern approach. The `nz.json` guide joins the
Onehunga waterfront to the western network.

Regenerate the five binary assets from the retained source polygons:

```sh
PYTHONPATH=Tools/maritime-routing-data python3 - <<'PYCOAST'
import json
from pathlib import Path
from shapely.geometry import shape
from build_coast import polygons, write_layer

for region in ["santarem", "st-lawrence", "cape-cod", "new-york-east-river", "manukau"]:
    source = Path(f"Tools/maritime-routing-data/regions/{region}-base-land.geojson")
    land = shape(json.loads(source.read_text()))
    write_layer(Path(f"Passage.Routing/Network/Data/Geography/Land/land-{region}-base.wkb.gz"), polygons(land))
PYCOAST
```

Synchronize `assets.json` and run `python3 Passage.Routing/Network/Data/verify-assets.py`.
See the [audit and retained reference geography](../../../docs/routing/river-canal-repair-2026-12-23/README.md).

### External global open-sea clearance reference (server only)

`Passage.Routing/Tools/build-global-land-index.py` converts the full-detail OSM split land polygon
shapefile into a separately versioned SQLite database with an R*Tree. The
shapefile itself is not embedded in `Passage.Routing` and is not copied into the
mobile app. The runtime opens the database read-only, fetches polygons whose
indexed bounds touch a candidate chord plus its 10 NM clearance buffer, and
checks the complete chord. Dateline queries search shifted index envelopes.
Latitude coverage follows the source extent (-90° to 83.665°); outside that
extent or when the database is missing, corrupt, or unreadable the reference
returns unavailable.

Build from the extracted archive:

```sh
python3 Passage.Routing/Tools/build-global-land-index.py \
  --source /srv/passage/reference/land_polygons.shp \
  --archive /srv/passage/reference/land-polygons-split-4326.zip \
  --output /srv/passage/reference/land-polygons-2026-12-22.sqlite
```

The importer writes `<database>.manifest.json` beside the database. The loader
checks the full SHA-256 once on first use and also accepts `manifest.json` in
the same directory for the bundled dataset. Install each pair in a fresh version
directory and restart the host when switching versions. A missing manifest or
checksum mismatch makes the index unavailable. For the source used during
implementation, version `2026-12-22T08:00:00Z` contains 880,031 polygons. The
source archive SHA-256 is
`4a7eff0854fc0ed43c59adb5b63e667a8e847f2a0d35dcc64f15504740318f71`; the
shapefile SHA-256 is
`82f03e1277cacb140b69ec07c06979afb4095040cd6c355889f3c84e8f854c6e`. Source:
[osmdata.de land polygons](https://osmdata.openstreetmap.de/data/land-polygons.html).
© OpenStreetMap contributors, ODbL 1.0. Keep the adjacent manifest with each
deployed database so the dataset version and checksums remain attributable.

The rollout setting is server-side `PASSAGE_OPEN_SEA_CLEARANCE_MODE=Off|Shadow|Enabled`.
Unset and invalid values use `Enabled`. Without
`PASSAGE_GLOBAL_LAND_INDEX_PATH`, the library first checks
`data/open-sea/2026-12-22/land-index.sqlite` beside the host executable, then
searches ancestor folders for the sidecar in the movable `Passage.Routing`
project folder. Set `PASSAGE_GLOBAL_LAND_INDEX_PATH` to override that read-only
database path. Off keeps existing routing behavior and does not
require the file. Shadow logs per-route chord counts, clearance outcomes,
missing coverage and query timing while returning the established route.
Enabled runs the established regional refiner first, then uses the global index
to search for and validate additional detours. Saved guide links, required
points, and checked constrained sections take priority. In exposed water the
search targets at least 10 NM and accepts greater clearance when it makes a
checked route straighter. Unavailable data cannot authorize a new global
detour. The
local developer copy is stored inside the movable library folder at
`Passage.Routing/Network/Data/External/land-polygons-split-4326/2026-12-22/land-index.sqlite`.
Install each version beside the server executable under the documented data
path, or set `PASSAGE_GLOBAL_LAND_INDEX_PATH` to the selected version's
absolute path. Carry the database and its manifest when moving the library
folder, or rebuild the database from the manifest's source. The generated
SQLite file is excluded from Git and remains outside the DLL.
To roll back, set the mode to `Off` and restart the server; remove the database
only after no server process uses it. Keep both values server-side; never add
the database to the mobile package or routing DLL.

The clearance tests travel with the library under `Passage.Routing/Tests` and
run with `dotnet test Passage.Routing.Tests -c Release`.

### Inland corridors and lock approaches · December 2026

The five `axis-*.geojson` features contain derived centreline geometry,
a UTC snapshot and the OpenStreetMap way IDs. The WGS84 geometry uses longitude,
latitude order. © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright),
[ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/). The regional
`water-transit-*` and `land-transit-*` files use the same attribution as
the existing water extracts and coastline, respectively. The pinned outputs
and byte lengths are in `assets.json`.

To review or refresh a reach, retrieve its ordered waterway ways and the
surrounding natural water and reservoir rings, including multipolygon inner
rings. Assemble connected ways by common nodes. Preserve both sides of locks
and the islands excluded from the water polygons. On the lower Paraná, two
straight river chords intersected islands. The revised reaches follow the
connected open water inside the measured banks. At the first Volga–Don lock,
the mapped covered boat passage follows way 106893290 between the facing lock
walls. At the reservoir seam the two rings share the surveyed intermediate
mouth vertex. Check full line coverage before exporting any line.

Clip the water polygons to the reach, retaining intersecting components.
The extract boundary only limits which existing water is included. It cannot
turn land into water. For the Panama, Suez and Kiel coastline replacements,
clip the indexed land to each manifest extent and subtract only the corresponding
mapped canal polygon. Encode polygons as two-dimensional, gzip-compressed WKB.
Recompute the manifest, verify the embedded network fingerprint and run
the bidirectional waterway and port regression tests. A segment that leaves
mapped water requires review of the source geometry.

### Japanese harbour connections, December 2026

The old line between Suo-nada and Osaka Bay crossed islands and a section of
Honshu. Its first vertex east of Hiroshima could not be reached by the bounded
harbour search. The replacement connects the western bay exit, the central
Seto Inland Sea and Akashi Strait. Separate branches join the cargo basins at
Fukuyama and Mizushima. Tokyo Bay has connections for the current cargo
terminal, Kawasaki and Kisarazu. The historical Tokyo and Yokohama aliases
remain in the country catalogue. A northern Osaka Bay link avoids the southern
junction between Osaka and Kobe. The Kanmon Strait line meets Moji at its
eastern entrance so eastbound voyages leave directly. The two Shimizu links
connect Suruga Bay to either side of the Pacific network around Izu.

The coordinates in the graph corrections and Japanese guides are approximate
routing controls. The Seto alignment uses checked paths from the December 26
port positions, with additional turns selected around indexed islands and
breakwaters. The catalogue keeps land references at Naha, Kawasaki, Yokkaichi
and Sendai-Shiogama separate from the adjacent water anchors. Kashima retains
its exact cargo pin inside the breakwater. No guide has a land-check exemption.

Run `python3 Tools/maritime-routing-data/build-east-asia-harbours.py` from the
repository root with the pinned December 22 OSM land index in the external
data directory and the Python dependencies from the data tools. The six Japanese
replacement windows in `Geography/geographic-layers.json` use the union of
intersecting land polygons clipped to the specified bounds, including their
islands and holes. At Oita, subtract the mapped cargo harbour water already
used by the indexed checks to preserve the industrial basin. No buffer is
applied. Regenerate the asset hashes and run `verify-assets.py` after changes.
The test filter `FullyQualifiedName~JapanesePortTests` covers both directions
and includes nearby GPS controls with the ordinary strict clearance checks.

### South Korean harbour connections, December 2026

The Incheon and Mokpo replacement windows use the same clipped land source and build
script as the Japanese windows. They preserve the approaches beside the cargo
quay. Masan, Mokpo and Mukho retain their directory references and use
separate water anchors. The southern graph branches at Busan New Port for
Masan Bay and the passage south of Geoje towards Gwangyang. The western
connections join Pyeongtaek and Daesan to the Incheon channel and Yellow Sea.
These are approximate routing controls checked against indexed land.
Run the filter `FullyQualifiedName~SouthKoreanPortTests` for harbour pairs,
detour checks and nearby GPS endpoints.

## North American terminal approaches

The Canadian and US terminal windows, inland water polygons and connecting
routes use © OpenStreetMap contributors under [ODbL 1.0](https://www.openstreetmap.org/copyright).
Sources include the [OpenFreeMap snapshot](https://tiles.openfreemap.org/planet/20261220_080001_pt/tiles.json)
(OpenMapTiles water layer), the [Geofabrik Louisiana extract](https://download.geofabrik.de/north-america/us/louisiana.html)
of 26 December 2026 and the existing Welland Canal and St. Lawrence data.
The terminal windows replace coarse local shoreline detail. Inland water
coverage follows mapped polygons clipped around the river and lake routes.
Check both the directory reference and the water leg when updating a terminal.

## Pará and Uruguay estuaries

The Belém and Nueva Palmira approaches use © OpenStreetMap contributors,
[ODbL 1.0](https://www.openstreetmap.org/copyright), via the OpenFreeMap
20 December 2026 snapshot. The estuary water layer is the union of mapped
water polygons clipped to the approach neighbourhoods (zoom 12, water layer).
The clip limits coverage. Only the mapped water inside the clip contributes
to the shoreline check.

### Olvia fairway validation

The global shoreline marks 11 saved UAOCT guide links as conflicting near the Southern Bug.
All 21 chords of the 22-point Olvia directory guide are covered by the retained UAOCT mapped
water and disjoint from its land polygons in the Ukrainian river controls. These checks
use the historical E40-02 fairway relation 10991560 v2, Southern Bug water relation 12380714
v41 and Dnipro-Bug estuary relation 9419998. See the regional input and its role metadata.
The source-backed rule requires exact adjacent guide vertices in either order and the mapped
structure check. It gives no credit to a replacement chord or an arbitrary point in the river.
Run the offline polygon export tests before updating this geometry or its evidence.

### Mapped estuaries and harbour approaches

The [retained feature](../../../Tools/maritime-routing-data/regions/mapped-estuaries.geojson)
includes the source template, SHA-256 tile hashes and geographic windows.
These are zoom 12 OpenMapTiles water polygons from [OpenStreetMap contributors](https://www.openstreetmap.org/copyright),
ODbL 1.0, via [OpenFreeMap](https://openfreemap.org/). Coordinates are longitude and
latitude in degrees. Union neighbouring tiles in each window, clip, inset by
0.000022 degrees and discard components smaller than or equal to 0.000001
square degrees. In the Hunte window keep the connected river entering the Weser.
Normalize and union the components before exporting.

Regional checks and zero-clearance shoreline intersection checks share these water
polygons. Directory markers stay separate from the returned water line. Explicit
approaches follow the mapped channel, including the Hunte and Weser connection
and the Beaufort River reach to Port Royal Sound. No guide buffer provides
independent shoreline evidence. Retain island holes and verify harbour structures
on each update. Mapped surface water gives no depth, tide or bridge clearance.

Regenerate the embedded geometry from the repository root with Shapely 2.

```sh
PYTHONPATH=Tools/maritime-routing-data python3 -c 'from pathlib import Path; from polygon_export import export_polygons; export_polygons(Path("Tools/maritime-routing-data/regions/mapped-estuaries.geojson"), Path("Passage.Routing/Network/Data/Geography/Water/water-mapped-estuaries.wkb.gz"))'
python3 -O Passage.Routing/Network/Data/verify-assets.py
```

### Ocean connections

The graph connects Cumberland Sound to Davis Strait, passes north of the
Abacos and provides an offshore alternative around Vikna. The Corinth Canal
water polygon follows both mapped banks and joins the sea at the entrances.
The Oslofjord alignment skirts the island chain near the western shore. The
Tuamotu trunk turns north of the mapped atoll rim before continuing west.
Both corrections retain their original network junctions. The Oslofjord, Imari
Bay and Kantang exits were checked against the indexed OpenStreetMap land
polygons and the base shoreline. These connections use the same shoreline
checks as other graph edges.

### Great Lakes and St Lawrence connections

The Great Lakes, connecting rivers and lock passages use the mapped water
sources listed in [the data notices](THIRD-PARTY-NOTICES.md#great-lakes-lac-saint-pierre-and-kinuura).
The production assets represent water surfaces. Keep the island holes, independent
shoreline checks, terminal structures and lock approaches when rebuilding them.

* Assemble the outer and inner rings of the five OSM lake relations. Intersect
  with these WGS84 windows (west, south, east, north): Ontario
  `-79.65,43.14,-76.06,44.43`, Erie `-83.43,41.52,-78.97,42.92`, Huron
  `-84.84,42.97,-81.7,46.38`, Michigan `-87.80,41.61,-84.50,46.08` and
  Superior `-89.45,46.36,-84.30,48.36`. Simplify each at 0.00007 degrees
  with topology preservation, inset by 0.000105 degrees (two segments per
  quadrant) and intersect again with the original water to bound the result.
* Join the Detroit–St Clair, St Marys and Welland water multipolygons in
  their source windows, respectively `-83.31,41.94,-82.27,43.211`,
  `-84.64,45.924,-83.741,46.58` and `-79.33,42.83,-79.125,43.289`.
  Retain mapped water ways at the lock mouths. Union on a 0.0000001° grid.
* For Lac Saint-Pierre, use [GRHQ surface layer 23](https://servicescarto.mrnf.gouv.qc.ca/pes/rest/services/Territoire/GRHQ_WMS/MapServer/23),
  feature 6225764 (27 July 2026 revision). Clip to `-73.046,46.092,-72.538,46.328`
  in EPSG:4326, preserving the channel and island polygons. The directory
  coordinates and graph segments do not define any of the water boundaries.
* For each resource, split at whole degrees to limit spatial queries, retain
  polygon parts above 1e-11 square degrees, then gzip the WKB geometry collection.
  Check the full legs against the source water before updating the manifest.

The network uses the mapped Welland Canal and Detroit–St Clair approaches
in place of the coarse interlake edge. The Welland anchor connects at its
own canal vertex so an Ontario arrival stops there. The Keweenaw junction
connects directly to open Lake Superior. The Montréal transit joins the
existing Seaway centreline at the northern tip of Île Sainte-Hélène.
The Kinuura port guide passes east of the Chita Peninsula into Mikawa Bay
and exits through Irago Strait. The guide supplies waypoints only.
Water coverage does not establish vessel draft, lock availability or authorisation
to enter a controlled channel.

## Regional river bank extracts

Water polygons are clipped from © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright) under ODbL 1.0. Source IDs use r for relations and w for ways. The Roslagen land extract uses the December 2026 split shoreline index.

- water-uruguaymain-banks-osm.wkb.gz — r1101792, r3474227
- water-pearlmain-banks-osm.wkb.gz — r65143, r6900827, r254018, r65090
- water-neuse-banks-osm.wkb.gz — r1226077, r14991390
- water-dvina-banks-osm.wkb.gz — r1620851, r1624816, r2837701
- water-riga-banks-osm.wkb.gz — r1269377, r5657406, w84914188, w181603222
- water-barrowriver-banks-osm.wkb.gz — r2311841, r3271896
- water-columbiainner-banks-osm.wkb.gz — r104541, r104856, r23183726
- water-jamesbend-banks-osm.wkb.gz — r11882587
- water-jameslower-banks-osm.wkb.gz — r11556657, r11556658, r11882587, r8010561, r8010563, r8010564
- water-columbiaouter-banks-osm.wkb.gz — r104856, r2794428, r4471031
- water-willapa-banks-osm.wkb.gz — r11105873, r12202332, r129506, r3775070, r3775071, r4276422, w34155681, w142086878

The German river entrance layer uses the support outlines at the main
Gandersum opening from OpenStreetMap ways 483122722 and 483122723. The
submerged rotating gate (way 483123709) is separate from these supports.
The Leer bridge still requires independent clearance validation. Lower
Saxony's DOP20 orthophotos were used for visual comparison only.
The matching Ems land extract and water layer both retain the two supports.
The Jann-Berghaus bridge pier outlines (ways 488633894 and 496525004)
are about 47.3 m apart in this extract. The published opening width of
56.60 m in EmsSchO 1.1.2 does not resolve the mapped obstruction.

## Regional shoreline windows for port approaches

The coastal windows below use the split OSM land index listed in the
asset inventory (© OpenStreetMap contributors, ODbL 1.0). The geographic
layer registry gives the clipping bounds for each resource. The names
below identify mapped river and estuary polygons used to reconcile the
banks at mouths where the coastline alone closes the river. The bank
polygons and islands are carried into the strict check. No route line is
buffered to create mapped water.

| Window ID | Water layers intersecting the window |
| --- | --- |
| 02cf055933 | Coastline only |
| 0fdd23f7ae | Coastline only |
| 1682c54465 | SwedishHarbourChannelsEstuaryWater |
| 18e5bcf56b | Coastline only |
| 1e14a18407 | Coastline only |
| 2592af86d3 | Coastline only |
| 2c8bf886cf | CargoHarbourWater |
| 2ca66151cc | FrenchRiverEntrancesEstuaryWater |
| 2d529b8da5 | GermanRiverEntrancesEstuaryWater |
| 2d545b99a8 | Coastline only |
| 2d56e02e56 | Coastline only |
| 2fffc08154 | IndonesianHarbourChannelsEstuaryWater |
| 31e8262ebc | Coastline only |
| 36c07f5e31 | MappedEstuaryWater, RashidAndUmmAnNarEstuaryWater |
| 43ec796ed0 | UnitedStatesHarbourChannelsEstuaryWater |
| 45de2cf6c9 | SwedishHarbourChannelsEstuaryWater |
| 558b486f11 | SwedishHarbourChannelsEstuaryWater |
| 56100563c5 | IrishEstuariesEstuaryWater |
| 5c05b0ce24 | DanishHarbourChannelsEstuaryWater |
| 69045bf8e6 | Coastline only |
| 690a4bf0a4 | UnitedStatesHarbourChannelsEstuaryWater |
| 6b609f5382 | MalaysianRiverMouthsEstuaryWater |
| 6b8865d6e8 | CargoHarbourWater, DutchHarbourChannelsEstuaryWater |
| 6e8fe83625 | Coastline only |
| 72368157eb | DanishHarbourChannelsEstuaryWater |
| 786e85610b | CargoHarbourWater, MappedEstuaryWater |
| 8276ef8ccf | Coastline only |
| 8354695b69 | NorthAmericanInlandWater |
| 84f9409f0c | Coastline only |
| 8a511816b4 | IndonesianHarbourChannelsEstuaryWater |
| 8e80e554a7 | FrenchRiverEntrancesEstuaryWater |
| 95127dbd28 | DanishHarbourChannelsEstuaryWater |
| 962d6f13be | MappedEstuaryWater |
| 9e99ac1aa1 | GermanRiverEntrancesEstuaryWater |
| a894b10383 | UnitedStatesHarbourChannelsEstuaryWater |
| ac1cf7fca8 | BritishHarbourChannelsEstuaryWater |
| b1021abe5e | PatheinAndYangonEstuaryWater |
| ba1f116fed | UnitedStatesHarbourChannelsEstuaryWater |
| c4ef104323 | PatheinAndYangonEstuaryWater |
| ca3c7da8de | NorthAmericanInlandWater |
| d482f0be49 | UnitedStatesHarbourChannelsEstuaryWater |
| dac4f18f3e | NorthAmericanInlandWater |
| dc45e703ec | Coastline only |
| df3809f024 | GermanRiverEntrancesEstuaryWater |
| e1b936b10d | Coastline only |
| e79401f250 | Coastline only |
| f55e093d30 | Coastline only |
| f83ff712dd | Coastline only |
| f87022ecdc | CargoHarbourWater, DutchHarbourChannelsEstuaryWater |
| fb98688c0c | PedregalEstuaryWater |
| fccf5d3742 | CargoHarbourWater |
| fd3a1fcf5e | IrishEstuariesEstuaryWater |
| ff1e7d16d7 | Coastline only |

To check a crossing, project the bank polygons and the complete line
segment into the same metric coordinate system. Measure the nearest bank
over the full length and check the approach to every turn. The adaptive
cross-channel rule can require additional clearance above the 25 m floor.
For named ports, exclude the directory reference point from the geometry
audit and include every leg between the returned water points.

## Loire and Perquimans tidal reaches

The paired land and water extracts use the river surface boundaries from
© OpenStreetMap contributors, ODbL 1.0. The source snapshots are
[Loire estuary, relation 3509391, revision 17](https://www.openstreetmap.org/relation/3509391/history/17)
and [Perquimans River, relation 274727, revision 10](https://www.openstreetmap.org/relation/274727/history/10).
Each extract uses the closed water polygon with its inner rings removed.
The paired land layer clips the split coastal index at the registered bounds
and subtracts the mapped river surface. The mapped structures and the
minimum clearance rule still apply to all water legs.

The Loire guide follows the estuary downstream of the Montoir junction.
The Hertford guide starts in the Perquimans channel beside the waterfront.
The port directory coordinates remain available as aliases. The gauge of
the map and the calculated path do not establish a vessel's safe draft.

## Eastern Lake Pontchartrain

The estuary window follows the following mapped surfaces from © OpenStreetMap contributors, ODbL 1.0.

- [Lake Pontchartrain, relation 304641, version 44](https://www.openstreetmap.org/relation/304641/history/44)
- [The Rigolets, relation 1397772, version 10](https://www.openstreetmap.org/relation/1397772/history/10)
- [Lake St. Catherine, relation 308169, version 17](https://www.openstreetmap.org/relation/308169/history/17)

Clip the three mapped water polygons to the registered window and retain inner islands. Apply that union to the coastal bank extract and regenerate the paired polygons and hashes together.

## Rotterdam, Maasvlakte and Europoort

NLRTM starts on the Nieuwe Maas by the city waterfront. NLMSV starts at the former
cargo position in Europahaven. NLEUR retains the Calandkanaal branch. All three
approaches meet at the same North Sea entrance. Test both directions with the
independent shoreline check, since leg simplification can differ on arrival.

The mapped river and basin outlines are from © OpenStreetMap contributors,
[ODbL 1.0](https://www.openstreetmap.org/copyright), retrieved on 2027-01-01.
Assemble the outer and inner rings of [relation 1251633](https://www.openstreetmap.org/relation/1251633)
and union the closed water ways below, retaining islands. Clip the water union to
[4.018, 51.887, 4.489, 51.997]. For the two land replacements, subtract that
water from the prior bank polygons inside the windows in `geographic-layers.json`.

- Nieuwe Maas and Het Scheur: 606427798, 606427799, 130420416.
- Nieuwe Waterweg and Maasmond: 1100926385, 1100926382, 41954666.
- Terminal basins and connecting waterways: 6288765, 6289054, 597875323,
  41950360, 6288841.
