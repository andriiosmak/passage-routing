# Passage.Routing

Approximate offline maritime routing for .NET 10. Unsuitable for navigation.
See [usage and data sources](Passage.Routing/README.md). MIT covers original code.
[Third-party notices](Passage.Routing/Network/Data/THIRD-PARTY-NOTICES.md) apply to adapted code and datasets.

Install Passage.Routing 0.8.0 from a local feed during development.
For strict global clearance, initialize before serving requests.

```csharp
var router = await Passage.Routing.MaritimeRouteService.CreateIndexedDefaultAsync("/var/cache/passage");
```

The first online initialization requires the data-2026.12.22 release asset
land-index.sqlite (1,470,140,416 bytes). Until that asset is published,
set PASSAGE_GLOBAL_LAND_INDEX_PATH to the verified local database.
Use allowDownload: false for offline startup. Mount a persistent writable cache
across container replacements. The cache key includes the database digest.
Use one dataset per process. The synchronous factories perform local lookups only.

The shoreline is derived from © OpenStreetMap contributors under ODbL 1.0.
See [source and transformation details](Passage.Routing/Network/Data/README.md).
Reuse the existing database for code releases. Only run the builder manually
when the pinned source or generation logic changes.
