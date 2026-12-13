import unittest

from road_tile_coverage import segment_tiles


class SegmentTilesTests(unittest.TestCase):
    def test_includes_intermediate_chunks_without_osm_nodes(self):
        self.assertEqual(
            segment_tiles((100, 500), (2500, 500), 1000),
            {(0, 0), (1, 0), (2, 0)},
        )

    def test_includes_diagonal_chunks_crossed_by_the_segment(self):
        self.assertEqual(
            segment_tiles((100, 100), (1900, 1900), 1000),
            {(0, 0), (1, 1)},
        )

    def test_supports_negative_chunk_coordinates(self):
        self.assertEqual(
            segment_tiles((-1500, -500), (500, -500), 1000),
            {(-2, -1), (-1, -1), (0, -1)},
        )

    def test_edge_aligned_segment_is_assigned_to_both_rows(self):
        self.assertEqual(
            segment_tiles((100, 1000), (1900, 1000), 1000),
            {(0, 0), (1, 0), (0, 1), (1, 1)},
        )

    def test_endpoint_only_contact_does_not_add_neighboring_chunk(self):
        self.assertEqual(
            segment_tiles((100, 500), (1000, 500), 1000),
            {(0, 0)},
        )


if __name__ == "__main__":
    unittest.main()
