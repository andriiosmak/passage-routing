# Maritime routing third-party notices

The native C# algorithms adapt the packages below. They are not runtime JavaScript dependencies.

## Production coastal data

`marnet-5km.geojson.gz` is a coordinate/feature-order-preserving extraction of
Eurostat searoute commit `88a2e568a8e0144d1f5a81c3931a7bc2bcce6901`,
`modules/core/src/main/resources/marnet/marnet_plus_5km.gpkg`, under EUPL-1.2.
The complete upstream licence is included as `Licenses/EUPL-1.2.txt`. Its source and the
reproducible extraction script are documented in `README.md`.

`land-gshhg.wkb.gz` is derived from GSHHG 2.3.7 under LGPL-3.0-or-later.
The original notice and full LGPL/GPL texts are included as `Licenses/GSHHG-LICENSE.txt`,
`Licenses/GSHHG-LGPL-3.0.txt` and `Licenses/GPL-3.0.txt`. Source hashes, hierarchy handling, regional
resolution selection and reproducible transformations are documented in `README.md`.

`water-osm-approaches.wkb.gz`, `land-port-audit-osm.wkb.gz`,
`land-tsumekizaki-osm.wkb.gz`, `land-brisbane-osm.wkb.gz`,
`land-random-port-approaches.wkb.gz`, and
`water-riga-osm.wkb.gz` contain © OpenStreetMap
contributors data, made available under the Open Database License (ODbL) 1.0:
https://www.openstreetmap.org/copyright and https://opendatacommons.org/licenses/odbl/1-0/.
The full licence is included in `Licenses/ODbL-1.0.txt`. The separate OSM-derived layers and
transformation method are supplied with the source; preserve attribution, licence
and the applicable access/share-alike obligations when distributing or publicly
using this data or its output. Source snapshot receipts and exact offline queries
are supplied by `Tools/maritime-routing-data`. No map tile data is included.

The separate New Zealand approach layers contain derived OpenStreetMap land
polygons under the same ODbL and Toitū Te Whenua Land Information New Zealand
Topo50 coastline and river polygon data, Crown copyright, under
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The source extracts,
clipping, and asset generation are documented in `README.md`.

The Montréal Seaway graph replacement incorporates © OpenStreetMap contributors
canal centreline ways under ODbL 1.0. The supplemental connection and
`land-montreal-seaway.wkb.gz` and `water-montreal-seaway.wkb.gz` use the
Géobase du réseau hydrographique du Québec (GRHQ), Ministère des Ressources
naturelles et des Forêts, Gouvernement du Québec, released under
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
The source polygons and their transformations are documented in `README.md`.
The Canaveral harbour guide uses the U.S. Army Corps of Engineers National
Channel Framework, Florida East release 20261116.

The Kiel Canal water layer (`water-kiel-osm.wkb.gz`) contains six mapped
water areas from [Geofabrik Schleswig-Holstein](https://download.geofabrik.de/europe/germany/schleswig-holstein.html),
retrieved 2026-12-26, clipped to 0.002 degrees around the existing centreline.
© OpenStreetMap contributors, [ODbL 1.0](https://www.openstreetmap.org/copyright).

The Kiel Canal replacement centreline uses © OpenStreetMap contributors data
under ODbL 1.0. The source relation and provenance are documented in
`README.md`.

The Stockholm approach and local coastline source use Trafikverket's
national-interest fairway geography and © OpenStreetMap contributors
under ODbL 1.0. The Stockholm base patch is derived from GSHHG 2.3.7 under
LGPL-3.0-or-later and the separately sourced OSM sea-water geometry.
The source files and clipping method are documented in `README.md`.

NetTopologySuite 2.6.0 is BSD-3-Clause; its full pinned licence is included in `Licenses/NETTOPOLOGYSUITE-LICENSE.txt`. No JavaScript
or Python routing runtime is used.

## Historical test network dataset

The test-only `marnet-100km.geojson` is extracted without coordinate/feature-order changes from `searoute-ts` 2.3.0, commit `f837ac606c22796a0dfbe2a88f518f0494189bee`, `data/marnet.cjs`.

That source identifies the network as Eurostat searoute v3.5 `marnet_plus_100km` (2025), under EUPL-1.2, sourced from https://github.com/eurostat/searoute. Its README describes the Oak Ridge National Labs Global Shipping Lane Network enriched by Eurostat. The network is not covered by searoute-ts's MIT notice. Preserve this provenance and review the EUPL-1.2 redistribution obligations before distributing the dataset. The local searoute-ts checkout does not contain a separate full network licence text.

## searoute-ts 2.3.0

MIT License

Copyright (c) 2022-2026 Mayur Rawte

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## geojson-path-finder 2.1.0

## ISC License

Copyright (c) 2016, Per Liedman (per@liedman.net)

Permission to use, copy, modify, and/or distribute this software for any purpose with or without fee is hereby granted, provided that the above copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

## Turf 7.3.5

The MIT License (MIT)

Copyright (c) 2017 TurfJS

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

## tinyqueue 2.0.3

ISC License

Copyright (c) 2017, Vladimir Agafonkin

Permission to use, copy, modify, and/or distribute this software for any purpose
with or without fee is hereby granted, provided that the above copyright notice
and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH
REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF MERCHANTABILITY AND
FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT,
INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS
OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER
TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF
THIS SOFTWARE.

The Bradleys Head land addition is derived from the same pinned OSM land snapshot
and OSM water approach asset as the Sydney CBD correction. © OpenStreetMap
contributors, ODbL 1.0. The extraction extent and reproducible command are in
the accompanying data README.

The Yangtze approach centreline and the Gatun access-channel points are derived
in part from OpenStreetMap data accessed on 7 December 2026. © OpenStreetMap
contributors, ODbL 1.0. See the data README for source identifiers.

The Spike Island land polygon is derived from OpenStreetMap way 128067375,
version 13. © OpenStreetMap contributors, ODbL 1.0. The accompanying data README
records the source extract and transform.

## Amsterdam, Jacksonville and Kiel

Contains modified TOP10NL Waterdeel data from Kadaster, distributed through
PDOK under CC BY 4.0. The water polygons were selected, clipped, and inset.
Rijkswaterstaat NWB Vaarwegen centreline data is distributed under CC0 1.0.
See [Kadaster dataset metadata](https://api.pdok.nl/kadaster/brt-top10nl/ogc/v1?f=html)
and the [Rijkswaterstaat dataset metadata](https://data.overheid.nl/dataset/451c1e14-2ce3-4432-87fd-4bcfaa683a90).

The Jacksonville water and centreline derive from the U.S. Army Corps of
Engineers [National Channel Framework](https://www.arcgis.com/home/item.html?id=9227967a2748410983352b501c0c7b39).

Kiel Fjord shoreline, the Kiel Canal centreline, and the Møn shoreline used in
the evidence derive from OpenStreetMap. © OpenStreetMap contributors, ODbL 1.0.

## Additional eight port approaches

Five local coastal land corrections use the 2026-12-06 split land polygon
archive. © OpenStreetMap contributors, ODbL 1.0.

The Tilbury river geometry derives from Environment Agency WFD Cycle 3 Thames
Middle and Thames Lower water bodies. © Environment Agency copyright and/or
database right 2021. Contains Ordnance Survey data © Crown copyright and database
right 2021. Open Government Licence v3.0. See the [2019 classification metadata](https://environment.data.gov.uk/defra/8e5e6eb9-95aa-4e46-bf60-e99e37d1ecbb).

The New Orleans river geometry incorporates U.S. Army Corps of Engineers
National Channel Framework (Louisiana South 20260820) and U.S. Geological
Survey NHDPlus High Resolution StreamRiver areas, publicly released federal
geographic data.

The Manaus source and guide incorporate Brazil's Agência Nacional de Águas
(ANA) [Massas d'Água 2019](https://metadados.snirh.gov.br/geonetwork/srv/por/catalog.search#/metadata/7d054e5a-8cc9-403c-9f1a-085fd933610c),
Agência Nacional de Transportes Aquaviários (ANTAQ) [public navigation geography](https://www.gov.br/antaq/pt-br/central-de-conteudos/informacoes-geograficas),
and Instituto Nacional de Pesquisas Espaciais (INPE), PRODES Amazônia Legal,
[Hidrografia](https://terrabrasilis.dpi.inpe.br/geonetwork/srv/eng/catalog.search#/metadata/d18f51fd-f7fa-4e22-a6c3-485a06a29276).
The INPE hydrography and its derived portions remain available under
[CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). The Amazon
estuary also uses the existing GSHHG shoreline and archived OSM coastal data.
Source attribution, transforms and retrieval fingerprints for the derived
routing geometry are in the accompanying data README and audit sources manifest.

## Ukrainian port approach geography

The four `land-ukraine-*-approaches.wkb.gz` and
`water-ukraine-*-approaches.wkb.gz` assets and the related port guide coordinates
contain © OpenStreetMap contributors data under ODbL 1.0. They use the retained
6 December 2026 split coastline and bounded river-water and fairway map features
retrieved 20 December 2026. The derived source features and regeneration method
are included in the data README and the associated Ukrainian audit source
manifest. No satellite imagery or map tiles are packaged.

The Yangtze South Channel graph replacement uses a simplified centreline from
OpenStreetMap way 183886584. The Jiuduansha regression polygon is derived from
OpenStreetMap way 686485626. © OpenStreetMap contributors, ODbL 1.0.
Source links and review details are in
`docs/routing/shanghai-terminal-2026-12-23/README.md`.

The Antwerp Scheldt water correction is derived from
[OpenStreetMap relation 21119002](https://www.openstreetmap.org/relation/21119002),
© OpenStreetMap contributors, ODbL 1.0. The clipped source is retained in
`Tools/maritime-routing-data/regions/antwerp-scheldt-water.geojson`.

The Dubai transit coastline layer is derived from the 2026-12-23
[OSM split WGS84 land polygons](https://osmdata.openstreetmap.de/data/land-polygons.html),
© OpenStreetMap contributors, ODbL 1.0. The bounded source is retained in
`Tools/maritime-routing-data/regions/dubai-transit-coastline.geojson`.

The Keppel terminal approach uses the waterfront identified by
[OpenStreetMap way 75483216](https://www.openstreetmap.org/way/75483216),
© OpenStreetMap contributors, ODbL 1.0. Its guide is retained in
`Approaches/Data/sg.json`.

The Lianyungang, Seattle and Vancouver bounded coastline corrections and expanded
Dubai transit correction use the 2026-12-23 OSM split WGS84 land polygons.
© OpenStreetMap contributors, ODbL 1.0. Sources are retained under
`Tools/maritime-routing-data/regions`.

The expanded Antwerp Scheldt correction uses the mapped Western Scheldt main
fairway [OpenStreetMap relation 9745220](https://www.openstreetmap.org/relation/9745220)
and river relation 21119002, plus archived OSM split land polygons. Its
water and land sources are retained under `Tools/maritime-routing-data/regions`.
The Lianyungang offshore and Dammam clearance reference polygons use the same
2026-12-23 OSM split land dataset. © OpenStreetMap contributors, ODbL 1.0.

### River water used in the port regression review

© OpenStreetMap contributors, ODbL 1.0. Regional extracts from Geofabrik.
Coordinates use longitude and latitude (EPSG:4326). The river delta layer covers
the Nieuwe Waterweg, including both sides of its former clip boundary. The
Karnaphuli layer covers the mapped river upstream of the estuary. Clipping
preserves island holes. The saved guide review checks the channel against
mapped structures and keeps terminal positions fixed.

| Resource | Source | West, south, east, north | Source SHA-256 |
| --- | --- | --- | --- |
| water-river-delta-osm.wkb.gz | [Zuid-Holland](https://download.geofabrik.de/europe/netherlands/zuid-holland.html) | 4.00, 51.88, 4.30, 52.01 | 94af6cfff15a0e12011bb507238e89d2271f9b093d465eff9e27c6d1836cae2e |
| water-karnaphuli-osm.wkb.gz | [Bangladesh](https://download.geofabrik.de/asia/bangladesh.html) | 91.76, 22.18, 91.88, 22.37 | 76dc600b86d2df40ada461beda85d00e30bb8c13990dc93ba48635fdbce4e365 |

Read the OSM multipolygon layer with the indicated bounding box, retain
water and riverbank features, make the polygons valid, union them and
intersect with the bounding box. Serialize as two-dimensional WKB wrapped
in gzip with a zero timestamp. Verify the resulting assets against assets.json.

## Manchester Ship Canal, Southampton Water and Panama Canal

The Manchester and Panama canal centrelines, Southampton approach and
`water-gb-osm.wkb.gz` and `water-panama-osm.wkb.gz` use © OpenStreetMap
contributors data under ODbL 1.0, from Geofabrik December 2026 extracts
for Greater Manchester, Cheshire, Merseyside, Hampshire and Panama.
The water layers contain mapped polygons clipped around the selected
approaches. The centreline itself does not establish water coverage.
See [OpenStreetMap attribution](https://www.openstreetmap.org/copyright)
and the [Geofabrik downloads](https://download.geofabrik.de/).

## River mouths and Sydney Harbour

`water-amazon-estuary-osm.wkb.gz` contains the connected mapped water
polygon at the Amazon mouth clipped to 51.1°W–48.9°W, 0.6°S–1.1°N.
© OpenStreetMap contributors, ODbL 1.0, Geofabrik Norte extract
of 24 December 2026. The river polygon retains the mapped island holes.

`water-sydney-nsw.wkb.gz` is a Sydney Harbour clip of the archived
[NSW Spatial Services water reference](../../../docs/routing/open-sea-clearance-2026-12-21/README.md)
covering 151.18°E–151.32°E, 33.872°S–33.80°S. © State of New South Wales
(Spatial Services). These water polygons only resolve coastline overlaps
inside the mapped waterways and do not provide offshore clearance.

## Suez Canal

The Suez passage uses [OpenStreetMap way 925360882](https://www.openstreetmap.org/way/925360882)
and [way 5038117](https://www.openstreetmap.org/way/5038117) between the existing
network junctions. The centreline and `water-suez-osm.wkb.gz` are derived from
© OpenStreetMap contributors, [ODbL 1.0](https://www.openstreetmap.org/copyright),
[Geofabrik Egypt](https://download.geofabrik.de/africa/egypt.html), retrieved 2026-12-26.
The water layer is the union of intersecting mapped water areas clipped to
0.003 degrees around the line. The clip does not add water to those polygons.

## Reviewed directory approaches

`water-review37-osm.wkb.gz` contains water polygons derived from
© OpenStreetMap contributors, [ODbL 1.0](https://www.openstreetmap.org/copyright).
The Colne estuary uses the [Essex extract](https://download.geofabrik.de/europe/united-kingdom/england/essex.html)
and [River Colne way 145920552](https://www.openstreetmap.org/way/145920552).
The other areas use the split OSM land polygons in the 2026-12-22 global index
(SHA-256 `2d937e89278371f43ffa7db1fe31d5bf38e43a68537cb21ace85cbfa707e5af7`).
The extract covers São Sebastião, Gdańsk, Mikawa, Port Hueneme and the
San Joaquin–Suisun passage. In each local window subtract the union of
all intersecting shoreline land shapes, including islands, from the window.
For the Colne, polygonize the mapped coastline and retain the tidal water
containing the Hythe marker. Intersect the resulting mapped water with
the local approach clip (0.0018 degrees), keep connected polygon components
intersecting the approach, and union the pieces as two-dimensional WKB.
Only the existing mapped water inside the clip is retained. The guides
describe routing geometry, with no exemption from final shoreline checks.

The same split OSM shoreline supplies the coast at the San Sebastián and
Ushuaia gateways via the Beagle Channel and Le Maire Strait, Santos and
Wilhelmshaven. Only mapped water intersecting these approaches is retained,
clipped at 0.003 degrees. The Colne source is the
[Geofabrik Essex extract](https://download.geofabrik.de/europe/united-kingdom/england/essex.html).

Six `land-*-harbour-osm.wkb.gz` files are local solid-land replacements for
São Sebastião, Rouen, Colchester, Gdańsk, Antioch and Port Hueneme. Each
window in `geographic-layers.json` uses the union of all intersecting OSM
land polygons clipped to those bounds, with their mapped holes and islands.
The Rouen and Colchester windows also preserve the mapped Seine and tidal
Colne water boundaries from the sources above. These are shoreline
corrections. Existing terminal, segment, clearance and structure checks apply.

The local `land-*-coast-osm.wkb.gz` layers use the OpenStreetMap
land-polygons-split-4326 dataset from the global land index, clipped to the
bounds recorded in geographic-layers.json. They retain the detailed coastline
and islands at the reviewed approaches. © OpenStreetMap contributors, ODbL.

The transit axes, mapped water extracts and lock-area land corrections in
0.9.1 also contain data © OpenStreetMap contributors, ODbL 1.0.
See the [corridor sources and processing notes](README.md#inland-corridors-and-lock-approaches--december-2026)
and the source way lists in the individual axis features.

### Cargo harbour water

The embedded cargo harbour water layer contains data © OpenStreetMap
contributors, licensed under the [Open Database License 1.0](https://opendatacommons.org/licenses/odbl/1-0/).
See [OpenStreetMap copyright and attribution](https://www.openstreetmap.org/copyright).
The source is the OpenFreeMap planet vector tile snapshot
`20261220_080001_pt` at zoom levels 12 and 14. The layer combines mapped
water polygons, excluding intermittent water and tunnels, clipped to harbour
and river areas, merged across tile boundaries, simplified and subdivided for
spatial queries. The derived water database is distributed under ODbL 1.0
as gzip-compressed WKB in longitude, latitude order (WGS 84).

The harbour land windows for JPKSM, JPOIT, JPTMK, JPNGS, JPFYM,
JPCHB, KRINC and KRMOK use the December 22 split OSM land polygons described above.
JPOIT also uses the cargo harbour water layer. © OpenStreetMap contributors,
ODbL 1.0. See the [data guide](README.md#japanese-harbour-connections-december-2026)
for the clipping and reconstruction process.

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

## Mapped estuaries and harbour approaches

The water layer `water-mapped-estuaries.wkb.gz`, the retained source feature
`mapped-estuaries.geojson` and corresponding approach coordinates derive from
[OpenStreetMap contributors](https://www.openstreetmap.org/copyright)
under [ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/).
The [OpenMapTiles](https://openmaptiles.org/) water layer was supplied by
[OpenFreeMap](https://openfreemap.org/). The geographic feature and source tile
hashes accompany the data tools. See the data README for regeneration instructions.

## Great Lakes, Lac Saint-Pierre and Kinuura

`water-great-lakes-osm.wkb.gz` derives from © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright),
[ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/). The lake water relations
(Erie, Huron, Michigan, Ontario, Superior) are 4039900 v239, 1205151 v795, 1205149 v459, 1206310 v513, 4039486 v1008.
The Detroit and St Clair system uses 5678328 v70, 4228055 v202, 4229750 v22;
the Welland Canal uses 2653111 v4, 3794578 v2, 1726697 v3 and the
mapped water ways at the lock approaches. St Marys River uses
5793581 v9, 5793579 v6, 5793582 v5, 5793596 v4, 5793595 v2, 5793601 v4, 5793597 v4, 5803167 v4.
The retained water, shared channel guides and derived graph connections
are available under ODbL. Keep the licence and this attribution with the data.

`water-lac-saint-pierre.wkb.gz` is a geographic clip of Fleuve Saint-Laurent
surface feature 6225764, [Géobase du réseau hydrographique du Québec](https://www.donneesquebec.ca/recherche/dataset/grhq),
© Gouvernement du Québec, Ministère des Ressources naturelles et des Forêts,
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The clip retains
interior rings. No lake or river geometry has been extended to cover a route.

The Kinuura guide was checked against the split OSM coastline and the
[Geospatial Information Authority of Japan vector map](https://maps.gsi.go.jp/development/ichiran.html)
(`experimental_bvmap`, zoom 13, waterarea). The GSI tiles are verification
evidence and are not embedded in the library.

## Corinth Canal

`water-corinth-canal-osm.wkb.gz` and the canal alignment derive from
© [OpenStreetMap contributors](https://www.openstreetmap.org/copyright),
[ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/). The alignment uses
way 165079335. The bank polygon joins ways 436023101, 130061177, 436023099,
436023098, 393924014, 863200209, 863200210 and 436023100, with entrance
shorelines from 128639932 and 8897100. Keep this attribution with the data.

## Offshore connections and port approaches

The Oslofjord and Tuamotu corrections and the Bar, Hasle, Imari, Kantang and
Plymouth approaches use geometry derived from © [OpenStreetMap contributors](https://www.openstreetmap.org/copyright),
[ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/). The source is the
split land polygon index pinned in this bundle. Retain this notice and the
ODbL licence with the derived data. The Plymouth inner branch follows the
existing Roanoke guide and the Plymouth exit turns into Albemarle Sound.
