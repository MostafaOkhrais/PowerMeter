import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "app"))
import calibration as cal

class CalibrationTest(unittest.TestCase):
    def test_no_points_changes_nothing(self):
        self.assertEqual(cal.apply([], 42.0), 42.0)

    def test_one_point_is_offset(self):
        self.assertAlmostEqual(cal.apply([[40, 46]], 80), 86)

    def test_linear_fit(self):
        pts = [[x, 3 + 1.1 * x] for x in (20, 50, 90)]
        self.assertAlmostEqual(cal.apply(pts, 70), 80)
        self.assertAlmostEqual(cal.error_w(pts), 0)

    def test_close_loads_keep_slope_one(self):
        self.assertEqual(cal.fit([[40, 45], [43, 55]])[1], 1.0)

    def test_bad_slope_is_clamped(self):
        self.assertEqual(cal.fit([[20, 20], [40, 200]])[1], 1.6)

    def test_error_needs_three(self):
        self.assertIsNone(cal.error_w([[20, 25], [60, 70]]))

    def test_same_load_replaces(self):
        self.assertEqual(cal.add([[40, 45]], 41, 50), [[41, 50]])

    def test_state_replaces_only_same_state(self):
        pts = cal.add([], 20, 25, "idle")
        pts = cal.add(pts, 21, 33, "video")
        pts = cal.add(pts, 30, 36, "idle")
        self.assertEqual(pts, [[21, 33, "video"], [30, 36, "idle"]])
        self.assertIsNone(cal.error_w(pts))

if __name__ == "__main__":
    unittest.main()
