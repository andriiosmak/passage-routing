# Passage.Routing 0.10.0 candidate

The corrected master route baseline includes the Seaway water junction and the
Sorel channel gate. The primary checkout supplied the directory, Gulf crossing
and Finnish approach changes. The test version is 0.10.0. No external package,
API or mobile references are changed here.

## Migration

Discovery from a separate archive of 1c547d2 returned 931 engine rows and
546 self-test rows. Ten rows shared truncated xUnit names. Named malformed
JSON cases now distinguish all of them. The release inventory records each
theory input and compares the exact case names at execution. Public directory
tests, Gulf cases, the index contract, land controls, catalogue validation
and negative input tests account for 86 additions. Deduplicating reciprocal
controls removes 84 calculations while retaining credit for both terminals.
This gives 1,479 discovered cases at the initial review. Three repeated regional
rows were then consolidated and seven guard cases were added. The updated
candidate discovers 1,585 rows across 55 test classes. The 102 additional
rows exercise navigation, repair and shoreline failure handling. The eight
execution suites contain 39 unit, 252 exception, 21 contract, 11 data,
1 infrastructure, 615 routing, 201 geography and 445 port cases. Each case
executes in exactly one suite.

Use `python3 scripts/compare-baseline.py ENGINE_LIST SELF_LIST` with the two
Release `--list-tests` outputs from master for a row-by-row migration map.
`python3 scripts/test-evidence.py` associates the candidate cases with source
paths and execution steps. The reports are generated in the test project's
TestResults directory. The seven Category traits describe behaviour. Suite
moves negative checks into the separate Exceptions step without assigning
a second Category. Full discovery must equal the multiset union of steps.

## Port evidence

The reviewed list is the historical selection. Its 265 rows include DEKIE,
which has no current directory position. The independent Kiel approach
remains in RandomVoyageApproachRegressionTests. The 264 directional controls
name another 97 partner-only ports. All 361 active codes exist. The catalogue
records 127 codes whose historical coordinates differ from current data.
The coordinate order in the reviewed list is latitude then longitude.
The production JSON stores longitude then latitude. A coordinate match
can select the directory entry. Reviewed alternate positions have priority
where a historical approach is the focus of the assertion.

The 42 reciprocal rows share all stops, modes and ordered checks. They
produce 222 unordered pairs, 444 directional cases and 528 primary-port
assertions. Singapore to Ust-Luga remains its own typed-stop calculation.
The 55 named sample controls have 44 exact directory positions, 52
independently recorded alternatives and 14 GPS endpoints. Both sea-side
variants are positional aliases, unrelated to missing directory entries.
The independent catalogue records 14 sampled GPS controls. The newly
generated historical-controls.tsv lists alternate positions by source.
The reviewed controls exclude 127 codes from automatic pin replacement.
The historical list CSV remains the evidence of inclusion and historical
batches. Test data for the executable directions comes from port-controls.csv.
Open-sea fallback decisions in console logs must be examined separately
from returned validation flags. A fallback count alone cannot establish
whether a route was uncertain.

Los Angeles–Long Beach, La Baie–Québec City and Sault Ste. Marie–Thunder Bay
are represented twice in the regional theory. Each entry already loops over
both directions. Their reversed entries had identical checks and were removed. The surviving tests retain both endpoint orders.
The Los Angeles terminal is an alternate approach pin. The Montréal–Québec
control shares a regional input, but the regional assertions additionally
check the entire indexed water path and endpoint proximity. Waterway cases
preserve required gates and distance ceilings. Keep different assertion
profiles visible when reviewing consolidation. The sampled GPS controls
preserve the exact supplied position and the endpoint kind.

The St. Lawrence test keeps the Montréal cargo reference separate from
the Seaway water endpoint. The Sorel check uses the historical channel
guide and the 250 m tolerance. Both expectations came from master.
The Canadian waterway resource contains both expected guide vertices. The
`WaterwayTransitTests` segment check uses 0.25 km and the mapped water
length is capped at 147 nautical miles. The bidirectional river test
independently bounds the full water distance at 120–155 nautical miles.
These checks verify a pinned approach dataset. They do not establish a new
hydrographic survey.

## Fixtures and source retention

All twenty fixture resources retain their original names and bytes.
The review report records SHA-256 and the consuming classes, including
the dynamically selected port review files. The copied output uses the
same case as the source. Longitude precedes latitude for geographic JSON
and WKB polygon vertices. Catalogue controls and historical vessel cases
carry their own named fields.

* The independent Sydney and Ukrainian WKB polygons guard against a
  route crossing a headland or spit. Retain the existing source notices
  and attribution in the geographic data documentation.
* Reviewed Seattle, Vancouver and Lianyungang coastlines, Dubai land
  geometry and Jiuduansha evidence test crossings independently of the solver.
  The Antwerp fairway records the historical OSM and PDOK evidence.
* Busy ports and the national selection protect sampled partner choices.
  Named voyages and random controls retain GPS pins, direction, distance,
  coastline rectangles, and negative voyage expectations.
* The three earlier candidate exports contain 5, 21 and 25 rows. Each
  primary also occurs in the controls. Their archived offshore points
  remain available for provenance. They do not create another implicit
  batch of green tests.
* The coarse reference graph, synthetic networks and golden routes are
  used together by the compatibility tests. The same-vertex defect and
  the excluded polar edge have separate corrected expectations.

## Contract and gate review

Code lookup accepts uppercase country letters followed by three uppercase
letters or digits 2–9. Null and malformed inputs throw exact argument
exceptions naming the lookup parameter. Missing valid keys produce
KeyNotFoundException. Coordinate construction stores the optional terminal
identifier. Resolution occurs on routing. Both service entry points check
caller cancellation before validating stops. Input validation precedes graph
calculation. Cancellation retains the original token. Invalid directory
streams are parsed independently of the process-wide lazy directory.

Inspect scripts/failure-paths.tsv and the generated failure-coverage.tsv
before releasing. The current scanner is conservative. It inventories
explicit throws, cancellations, catches and selected false and null
fallbacks. It cannot certify implicit dependency faults, every conditional
expression, static initialization or branch reachability. CalculationUnavailable
has no direct emitting source site in the routing library. Do not fabricate
a constructor result as evidence of an engine failure. The reviewed inventory has 299 test-linked sites and one unreachable
comparison. In TryOffshoreCorridor the second search starts at left + 1,
so a returned right index always exceeds left. The adjacent-index test
checks the shortest valid interval. The release gate rejects new,
unreviewed or missing sites. Enabling or bypassing a Git
hook cannot turn an incomplete review into a successful workflow.
