# Changelog

## 0.11.4

- Resolve narrow coastal turns sooner by trying a finer grid first on short legs. Includes the changes below.

## 0.11.3 (unpublished)

- Check terminal guide connections to nearby coordinate stops and try fully validated bends close to either end of a blocked coastal leg. Includes the harbour and channel changes below.

## 0.11.2 (unpublished)

- Restore the Rotterdam city approach, add Maasvlakte as a separate port and refine the Europoort approach. Update the mapped banks along their shared route to the North Sea.

## 0.11.1

- Correct port positions and harbour approaches, including US coastal ports, rivers and the Great Lakes.
- Connect named ports to exact GPS stops using checked harbour turns and more detailed shoreline data.
- Index nearby channel banks to speed up clearance checks and try regional recovery earlier when a network connection stalls.

## 0.9.3

- Connect Oslo and Kópavogur through Oslofjord and around the Reykjanes peninsula, including the Oslo–Kópavogur voyage in both directions.
- Use harbour guides at matching exact water positions and check alternative coordinate connections against the indexed shoreline.
- Search locally for short GPS legs and repair obstructed guide sections while retaining exact endpoints.
- Check minimum GPS clearance before graph search and preserve separate port markers when a nearby checked water anchor is needed.

## 0.9.2

- Add cargo terminal approaches for the 2025 top-200 port directory, including connections to the lower Paraná, Yangtze, Scheldt and Elbe.
- Update mapped water around harbour entrances and inland channels using OpenStreetMap water polygons. The routing asset manifest includes the new water layer and country guides.

## 0.9.1

- Restore through routes on the Welland, Ghent–Terneuzen, Danube–Black Sea and Volga–Don canals and the lower Paraná using connected, mapped waterway geometry.
- Correct lock approaches and shoreline classification on Panama, Suez and Kiel. New York to San Francisco follows Panama in both directions with the standard port settings.
- Resolve inland water validation gaps along the Houston Ship Channel, Yangtze, Rhine, lower Danube and Amazon. Correct the Santarém approach at the riverbank.
- Join ports to mapped channel segments before the offshore exit when the water connection passes clearance checks. This removes overshoots on the Mississippi and long excursions in the Strait of Malacca.
- Share the appropriate Thames reach for London and London Gateway. Preserve the Dartford water anchor and the earlier London directory alias. Correct the North Sea Canal junction and use the appropriate Hong Kong harbour entrance for eastern and western approaches.
- Add two-way port regression checks for 31 waterways and coverage for London, Amsterdam, Hong Kong, Panama and sparse network attachments.
