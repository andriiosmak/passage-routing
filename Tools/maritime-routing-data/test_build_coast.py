"""Offline geometry/parser regressions; no downloads or application/provider requests."""
import unittest
from shapely.geometry import box, Polygon
from shapely.ops import unary_union
from build_coast import coastal_water, water_geometries, water_tiles


def member(identity, points, role):
    return {'type': 'way', 'ref': identity, 'role': role,
            'geometry': [{'lon': x, 'lat': y} for x, y in points]}


class CoastBuildTests(unittest.TestCase):
    """Protect real mapped water boundaries, holes, connectivity, and bounded runtime tiles."""

    def test_multipolygon_preserves_island_and_deduplicates_member_way(self):
        outer = [(0, 0), (4, 0), (4, 4), (0, 4), (0, 0)]
        inner = [(1, 1), (2, 1), (2, 2), (1, 2), (1, 1)]
        relation = {'type': 'relation', 'id': 1, 'tags': {'type': 'multipolygon'},
                    'members': [member(2, outer, 'outer'), member(3, inner, 'inner')]}
        way = {'type': 'way', 'id': 2, 'geometry': member(2, outer, '')['geometry']}
        water = unary_union(water_geometries([relation, way]))
        self.assertEqual(water.area, 15)
        self.assertFalse(water.covers(box(1.1, 1.1, 1.9, 1.9)))

    def test_incomplete_relation_is_rejected_instead_of_drawing_a_closing_chord(self):
        broken = {'type': 'relation', 'id': 9, 'tags': {'type': 'multipolygon'},
                  'members': [member(1, [(0, 0), (1, 0), (1, 1)], 'outer')]}
        with self.assertRaisesRegex(ValueError, 'Broken outer rings'):
            water_geometries([broken])

    def test_river_mouth_touching_the_coast_is_kept_but_an_inland_pond_is_not(self):
        land = [box(0, 0, 10, 10)]
        river = box(2, 0, 3, 5)
        pond = box(6, 6, 7, 7)
        result = coastal_water(unary_union([river, pond]), land, box(-1, -1, 11, 11))
        self.assertTrue(result.equals(river))

    def test_water_tiles_keep_the_same_geometry_including_islands(self):
        water = Polygon([(0, 0), (.08, 0), (.08, .07), (0, .07), (0, 0)],
                        [[(.03, .03), (.04, .03), (.04, .04), (.03, .04), (.03, .03)]])
        tiles = water_tiles(water)
        self.assertGreater(len(tiles), 1)
        self.assertLess(unary_union(tiles).symmetric_difference(water).area, 1e-15)


if __name__ == '__main__':
    unittest.main()
