# Add a port or correct a maritime route

Start with a fresh calculation. Record the directory coordinates, optional terminal
identifier, stop kinds, direction and other endpoint. Inspect each leg’s
`WaterPoints` and compare the first suspect segment with independent shoreline
or harbour evidence. A schematic link to a directory marker can cross a quay.
A water segment crossing the quay is a defect.

## Choose the layer

| Evidence | Change | Example |
| --- | --- | --- |
| Known land is classified as water, or a real channel is blocked by the mask | Correct the geographic layer | Sydney CBD and Bradleys Head |
| Several voyages share the same bad offshore connection or canal line | Repair the network | Kiel Canal |
| The network and shoreline are sound but the route misses a particular berth or entrance | Add a port approach | Brisbane River |

A port may need more than one correction. Recalculate after each change.
If the default route already reaches the intended water anchor through the correct
entrance, no catalogue entry is needed. Keep location-specific rules in data.

## Correct geography

1. Record the source, date, licence, extent and regeneration steps in the
   [data notes](README.md). Keep generators and source inputs under
   `Tools/maritime-routing-data` at repository root.
2. Store the scoped polygon layer under `Geography/Land` or `Geography/Water`
   as compressed WKB. Register its embedded resource in the library project
   and reference the same logical name in `Geography/geographic-layers.json`.
3. Use `regionalLand` for land shared by both policies. Port-only land and
   mapped water affect port routing. Strict GPS checks exclude mapped-water
   overrides. A base-land replacement removes existing coverage inside its
   bounds, so verify the entire window and its edges.

For Sydney, check a known CBD land point and an open harbour point. Test
the original crossing segment as well as the Sydney–Auckland route in both directions.

## Repair a shared network connection

Add an ordered operation to `Graph/network-corrections.json`. Match the pinned
source segment precisely. Preserve the external junctions and verify that
traffic can still enter and leave at both ends. For a replacement spanning
several lines, check all connections to the remaining graph. Register any new
centreline resource in the project. Exercise an unrelated route using the same junction.

## Add a port approach

1. Open [Australia’s catalogue](../../Approaches/Data/au.json) for a complete
   example. Use the lowercase two-letter country or territory code under
   `Passage.Routing/Approaches/Data`. New JSON files are embedded automatically.
2. Add a named entry to `ports`. Copy exact directory positions into `aliases`.
   JSON uses **[longitude, latitude]**. Brisbane’s `[153.151546, -27.400043]`
   corresponds to `RouteStop.Port(-27.400043, 153.151546)` in C#.
3. Order the `guide` from the verified terminal water anchor outward to the
   network. Include at least two points. The last point is the default network
   gateway. Use `additionalWaypoint` for a single hint on port-to-port routes.
4. For ports sharing a river, see [China’s catalogue](../../Approaches/Data/cn.json).
   Define one ordered waterway and select each anchor with zero-based
   `waterwayStart`. A positive `riverCorridorOrder` creates buffered mapped
   water and must be unique across countries. Use it only with evidence for the corridor.
5. An optional `identifier` resolves to the first alias and overrides the supplied
   directory position. Document new identifiers in the library README. Keep
   aliases unique and identifiers unique ignoring case.

## Verify the change

Add a regression with the original endpoints in both directions. Check the
terminal, entrance and full segments against independent controls. A route
that stops offshore can pass a land-intersection test. Include a nearby route
and an exact-coordinate case when changing shared geography.

For each changed runtime file, update its library-relative entry in
`Network/Data/assets.json` with the SHA-256 and size of the exact embedded bytes.
Remove entries for retired assets. From the repository root, substitute the
changed file for the example below.

```sh
file=Passage.Routing/Approaches/Data/au.json
shasum -a 256 "$file"
wc -c < "$file"
python3 Passage.Routing/Network/Data/verify-assets.py
dotnet test Passage.Routing.Tests -c Release
```

The verifier checks inventory and hashes. Route tests check behavior.
When testing a package in PassageAPI, also run `bash scripts/check-routing-package.sh`.
Record the before and after results and any source or coverage limitations.
These routes are approximate and unsuitable for navigation.
