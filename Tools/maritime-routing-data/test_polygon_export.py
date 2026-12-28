import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from polygon_export import export_polygons


class PolygonExportTests(unittest.TestCase):
    def test_independent_landsat_cells_match_five_retained_boundaries(self):
        from shapely.geometry import box, shape

        here = Path(__file__).parent
        controls = json.loads((here / "regions/landsat-harbour-checks.json").read_text())["controls"]
        self.assertEqual(len(controls), 10)
        seen = set()
        for control in controls:
            name = control["area"]
            classification = control["classification"]
            with self.subTest(area=name, classification=classification):
                self.assertNotIn((name, classification), seen)
                seen.add((name, classification))
                points = control["neighbourhood"]
                self.assertEqual([len(row) for row in points], [3, 3, 3])
                levels = [value for row in points for value in row]
                if classification == "water":
                    self.assertGreaterEqual(min(levels), 89)
                    self.assertLessEqual(max(levels), 100)
                else:
                    self.assertEqual(set(levels), {0})
                fixture = here.parents[1] / "Passage.Routing.Tests/Fixtures" / control["fixture"]
                geometry = shape(json.loads(fixture.read_text())["geometry"])
                x, y = control["longitude"], control["latitude"]
                half = 1.5 * 0.00025
                neighbourhood = box(x - half, y - half, x + half, y + half)
                # Antwerp records the fairway. The other four fixtures record land.
                if (name == "Antwerp") == (classification == "water"):
                    self.assertTrue(geometry.covers(neighbourhood))
                else:
                    self.assertTrue(geometry.disjoint(neighbourhood))
        for name in ["Antwerp", "Dubai", "Lianyungang", "Seattle", "Vancouver"]:
            self.assertIn((name, "water"), seen)
            self.assertIn((name, "land"), seen)


    def test_olvia_water_and_land_controls_cover_the_exact_saved_guide(self):
        from shapely.geometry import LineString, shape
        from hashlib import sha256

        root = Path(__file__).resolve().parents[2]
        retained = root / "Tools/maritime-routing-data/regions/ukraine-river-approaches-2026-12-20.geojson"
        document = json.loads(retained.read_text())
        controls = {feature["properties"]["role"]: shape(feature["geometry"])
                    for feature in document["features"] if feature["properties"]["unlocode"] == "UAOCT"}
        approaches = json.loads((root / "Passage.Routing/Approaches/Data/ua.json").read_text())
        terminal = next(row for row in approaches["ports"] if row["name"] == "Olvia")
        self.assertEqual("https://www.openstreetmap.org/relation/10991560/history/2", terminal["verifiedFairwaySource"])
        guide = terminal["guide"]
        self.assertEqual(22, len(guide))
        self.assertEqual("a7f8727078b22978249fc1ce09e8a7cc5d2e980dbafb014dd86cf2e04fa55786",
                         sha256(json.dumps(guide, separators=(",", ":")).encode()).hexdigest())
        for start, end in zip(guide, guide[1:]):
            chord = LineString([start, end])
            self.assertTrue(controls["water"].covers(chord), (start, end))
            self.assertTrue(controls["land"].disjoint(chord), (start, end))

    def test_deterministic_exports_and_failed_replacement(self):
        with TemporaryDirectory() as directory:
            source = Path(directory) / "source.json"
            target = Path(directory) / "output.gz"
            source.write_text(json.dumps({"geometry": {"type": "Polygon", "coordinates":
                [[[0, 0], [1, 0], [1, 1], [0, 0]]]}}))
            export_polygons(source, target, allow_single=True)
            expected = target.read_bytes()
            export_polygons(source, target, allow_single=True)
            self.assertEqual(expected, target.read_bytes())
            with self.assertRaises(ValueError):
                export_polygons(source, target)
            source.write_text("invalid")
            with self.assertRaises(ValueError):
                export_polygons(source, target)
            self.assertEqual(expected, target.read_bytes())
