"""History of quotas and the time left at the current pace: stable use, spikes, pauses, resets, too little data."""
from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

import history

H = 3600
RESET = 100 * H


def run(*points, reset=RESET) -> list[dict]:
    """points: (minutes, left)."""
    return [{"t": minutes * 60, "k": "claude|", "g": "", "l": "5h", "left": left, "r": reset} for minutes, left in points]


class EstimateTests(unittest.TestCase):
    def test_steady_use_gives_a_time(self) -> None:
        samples = run((0, 80), (30, 75), (60, 70), (90, 65), (120, 60))  # 10 points an hour
        pace = history.estimate(samples, 120 * 60 + 10)
        self.assertEqual(pace["rate"], 10.0)
        self.assertEqual(pace["empty_at"], 120 * 60 + 6 * H)
        self.assertEqual(pace["early"], pace["late"])
        self.assertFalse(pace["lasts"])

    def test_a_recent_spike_widens_the_range(self) -> None:
        samples = run((0, 80), (60, 76), (90, 74), (120, 60))
        pace = history.estimate(samples, 120 * 60)
        self.assertLess(pace["early"], pace["empty_at"])
        self.assertEqual(pace["late"], pace["empty_at"])

    def test_a_pause_hides_the_estimate(self) -> None:
        self.assertIsNone(history.estimate(run((0, 80), (30, 70), (60, 60), (120, 60)), 120 * 60))

    def test_a_reset_starts_a_new_cycle(self) -> None:
        samples = run((0, 40), (60, 20), reset=RESET) + run((90, 100), (120, 99), reset=RESET + 5 * H)
        self.assertIsNone(history.estimate(samples, 120 * 60))  # one point lost since the reset: too little

    def test_a_reset_before_empty_means_it_lasts(self) -> None:
        pace = history.estimate(run((0, 80), (60, 75), (120, 70), reset=150 * 60), 120 * 60)
        self.assertTrue(pace["lasts"])

    def test_too_little_data_or_old_data_says_nothing(self) -> None:
        for samples, now in ((run((0, 80), (10, 70)), 600), (run((0, 80), (60, 79)), 3600), ([], 0),
                             (run((0, 80), (60, 70)), 60 * 60 + history.FRESH + 1), (run((0, 10), (60, 0)), 3600)):
            with self.subTest(samples=samples):
                self.assertIsNone(history.estimate(samples, now))


class FileTests(unittest.TestCase):
    def setUp(self) -> None:
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.path = Path(folder.name) / "data" / "quota-history.jsonl"

    def lines(self) -> list[dict]:
        return [json.loads(line) for line in self.path.read_text("utf-8").splitlines()]

    def test_writes_changes_and_a_still_value_every_half_hour(self) -> None:
        store = history.History(self.path)
        limit = lambda left: [{"group": "", "label": "5h", "left": left, "resets": RESET}]
        store.record("claude|", limit(80), 1000)
        store.record("claude|", limit(80), 1000)  # the same reading, sent again
        store.record("claude|", limit(80), 1300)
        store.record("claude|", limit(79), 1600)
        store.record("claude|", limit(79), 1600 + history.STILL)
        self.assertEqual([(s["t"], s["left"]) for s in self.lines()], [(1000, 80), (1600, 79), (1600 + history.STILL, 79)])
        self.assertEqual(set(self.lines()[0]), {"t", "k", "g", "l", "left", "r"})

    def test_old_and_broken_lines_are_dropped_on_start(self) -> None:
        import time
        now = time.time()
        self.path.parent.mkdir(parents=True)
        self.path.write_text(json.dumps({"t": now - history.KEEP - 10, "k": "a", "l": "5h", "left": 1}) + "\n"
                             + json.dumps({"t": now - 60, "k": "a", "g": "", "l": "5h", "left": 2, "r": 0}) + "\n{\"t\": 1", "utf-8")
        store = history.History(self.path)
        self.assertEqual([s["left"] for s in self.lines()], [2])
        self.assertEqual(len(store.recent[("a", "", "5h")]), 1)

    def test_clear_removes_everything(self) -> None:
        store = history.History(self.path)
        store.record("claude|", [{"label": "5h", "left": 5, "resets": 0}], 10)
        store.clear()
        self.assertFalse(self.path.exists())
        self.assertIsNone(store.pace("claude|", "", "5h", 10))


if __name__ == "__main__":
    unittest.main()
