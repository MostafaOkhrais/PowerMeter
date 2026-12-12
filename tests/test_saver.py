import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "app"))
import saver

def fed(apps_w, fg="code", seconds=300):
    s = saver.Saver()
    for t in range(0, seconds, 2):
        s.observe(t, 2, {n: w * 2 / 3600 for n, w in apps_w.items()}, fg)
    return s

class SaverTest(unittest.TestCase):
    def test_background_hog_found(self):
        self.assertEqual([n for n, _ in fed({"chrome": 8, "code": 9, "tiny": 1}).hogs()], ["chrome"])

    def test_needs_enough_time(self):
        self.assertEqual(fed({"chrome": 8}, seconds=60).hogs(), [])

    def test_brightness_tip(self):
        self.assertEqual(saver.Saver().tips(90, 0.06)[0]["key"], "bright")
        self.assertEqual(saver.Saver().tips(40, 0.06), [])

    def test_quiet_hours_cross_midnight(self):
        self.assertTrue(saver.in_quiet(2, 23, 7))
        self.assertFalse(saver.in_quiet(12, 23, 7))
        self.assertFalse(saver.in_quiet(2, 0, 0))

    def test_no_repeat_and_hourly_cap(self):
        s, tips = saver.Saver(), [{"key": k, "text": k} for k in "abc"]
        self.assertEqual(s.due(0, 12, tips, 23, 7)["key"], "a")
        self.assertEqual(s.due(10, 12, tips, 23, 7)["key"], "b")
        self.assertIsNone(s.due(20, 12, tips, 23, 7))
        self.assertEqual(s.due(3700, 13, tips, 23, 7)["key"], "a")

if __name__ == "__main__":
    unittest.main()
