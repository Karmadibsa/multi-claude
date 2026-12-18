"""Règles d'alerte : une seule alerte par franchissement, pas de fausse remise à zéro, silence respecté."""
import json
import tempfile
import time
import unittest
from pathlib import Path

import alerts

KEY = ("claude", "Perso")
NOON = time.mktime((2026, 12, 17, 12, 0, 0, 0, 0, -1))
HOUR = 3600


class AlertsTest(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.path = Path(folder.name) / "data" / "alerts.json"
        self.alerts = self.new()

    def new(self):
        return alerts.Alerts(self.path, lambda path, data: path.write_bytes(data))

    def read(self, left, at, resets=NOON + 5 * HOUR, week=80, checked=None, target=None):
        (target or self.alerts).quotas(KEY, "Perso", [
            {"group": "", "label": "5h", "left": left, "resets": resets},
            {"group": "", "label": "7j", "left": week, "resets": NOON + 72 * HOUR}], at if checked is None else checked, at)

    def work(self, at, busy=0, waiting=0, idle=0):
        self.alerts.sessions(KEY, "Perso", {"busy": busy, "waiting": waiting, "idle": idle}, at)

    def kinds(self, target=None):
        return [event["kind"] for event in (target or self.alerts).events]

    # --- Quotas
    def test_each_threshold_fires_once(self):
        for step, left in enumerate((60, 24, 23, 10, 9, 5, 4, 0, 0)):
            self.read(left, NOON + step * 300)
        self.assertEqual([event["text"].split(" : ")[1].split(",")[0] for event in self.alerts.events],
                         ["24 % restants sur 5 h", "10 % restants sur 5 h", "5 % restants sur 5 h", "quota 5 h épuisé"])

    def test_big_drop_fires_once(self):
        self.read(80, NOON)
        self.read(3, NOON + 300)
        self.assertEqual(self.kinds(), ["low"])

    def test_low_alert_names_its_limit_and_level(self):
        # L'interface s'en sert pour effacer l'alerte quand le quota repasse au-dessus du seuil franchi.
        self.read(80, NOON)
        self.read(3, NOON + 300)
        event = self.alerts.events[0]
        self.assertEqual((event["group"], event["label"], event["left"], event["level"]), ("", "5h", 3, 5))
        self.assertIn("level", self.alerts.state(NOON + 300)["events"][0])

    def test_first_reading_is_only_a_baseline(self):
        self.read(4, NOON)
        self.assertEqual(self.kinds(), [])

    def test_restart_does_not_repeat(self):
        self.read(60, NOON)
        self.read(8, NOON + 300)
        again = self.new()
        self.read(8, NOON + 600, target=again)
        self.assertEqual(self.kinds(again), [])
        self.read(4, NOON + 900, target=again)
        self.assertEqual(self.kinds(again), ["low"])

    def test_verified_reset(self):
        self.read(60, NOON)
        self.read(0, NOON + 300)
        self.read(100, NOON + 5 * HOUR + 60, resets=0)
        self.assertEqual(self.kinds(), ["low", "back"])
        self.read(20, NOON + 7 * HOUR, resets=NOON + 10 * HOUR)
        self.assertEqual(self.kinds(), ["low", "back", "low"])

    def test_old_reading_is_ignored(self):
        self.read(60, NOON)
        self.read(8, NOON + 300)
        self.read(100, NOON + 6 * HOUR, checked=NOON + 5 * HOUR + 60)
        self.assertEqual(self.kinds(), ["low"])

    def test_rounding_up_is_not_a_reset(self):
        for step, left in enumerate((30, 25, 26, 25)):
            self.read(left, NOON + step * 300, resets=NOON + 5 * HOUR + step)
        self.assertEqual(self.kinds(), ["low"])

    def test_reset_of_a_comfortable_quota_is_silent(self):
        self.read(60, NOON)
        self.read(100, NOON + 5 * HOUR + 60, resets=NOON + 10 * HOUR)
        self.assertEqual(self.kinds(), [])

    def test_no_news_about_a_limit_blocked_by_another(self):
        self.read(20, NOON, week=0)
        self.read(100, NOON + 5 * HOUR + 60, resets=NOON + 10 * HOUR, week=0)
        self.assertEqual(self.kinds(), [])

    def test_disabled_threshold(self):
        self.alerts.change({"set": "level", "level": 25, "value": False}, NOON)
        self.read(60, NOON)
        self.read(20, NOON + 300)
        self.assertEqual(self.kinds(), [])
        self.alerts.change({"set": "level", "level": 25, "value": True}, NOON)
        self.read(19, NOON + 600)
        self.assertEqual(self.kinds(), [])

    # --- Sessions
    def test_waiting(self):
        self.work(NOON, busy=1)
        for second in range(2, 12, 2):
            self.work(NOON + second, waiting=1)
        self.assertEqual(self.kinds(), ["waiting"])

    def test_long_work_done(self):
        self.work(NOON, idle=1)
        for second in range(2, 60, 2):
            self.work(NOON + second, busy=1)
        for second in range(60, 70, 2):
            self.work(NOON + second, idle=1)
        self.assertEqual(self.kinds(), ["done"])

    def test_short_work_is_silent(self):
        self.work(NOON, idle=1)
        for second in range(2, 12, 2):
            self.work(NOON + second, busy=1)
        for second in range(12, 22, 2):
            self.work(NOON + second, idle=1)
        self.assertEqual(self.kinds(), [])

    def test_flicker_is_ignored(self):
        self.work(NOON, busy=1)
        self.work(NOON + 100, idle=1)
        self.work(NOON + 102, busy=1)
        self.work(NOON + 110, busy=1)
        self.assertEqual(self.kinds(), [])

    def test_closed_session_is_not_done(self):
        self.work(NOON, busy=1, idle=1)
        self.work(NOON + 100, idle=1)
        self.work(NOON + 110, idle=1)
        self.assertEqual(self.kinds(), [])

    def test_closed_window_is_silent(self):
        self.work(NOON, busy=1)
        self.alerts.sessions(KEY, "Perso", None, NOON + 100)
        self.work(NOON + 110, idle=1)
        self.work(NOON + 120, idle=1)
        self.assertEqual(self.kinds(), [])

    def test_same_activity_alert_is_spaced(self):
        self.work(NOON, busy=1)
        for start in (10, 30, 100):
            for second in (0, 4):
                self.work(NOON + start + second, waiting=1)
            for second in (8, 12):
                self.work(NOON + start + second, busy=1)
        self.assertEqual(self.kinds(), ["waiting", "waiting"])

    # --- Connexion et réglages
    def test_login_expires_once(self):
        for signed_out in (True, False, True, True):
            self.alerts.login(KEY, "Perso", signed_out, NOON)
        self.assertEqual(self.kinds(), ["login"])

    def test_rules_are_kept(self):
        self.alerts.change({"set": "done", "value": False}, NOON)
        self.alerts.change({"set": "account", "account": "claude|Perso", "value": False}, NOON)
        self.alerts.change({"set": "level", "level": 10, "value": False}, NOON)
        again = self.new()
        self.assertFalse(again.settings["done"])
        self.assertEqual(again.settings["muted"], ["claude|Perso"])
        self.assertEqual(again.settings["levels"], [25, 5])
        self.read(60, NOON, target=again)
        self.read(3, NOON + 300, target=again)
        self.assertEqual(self.kinds(again), [])

    def test_quiet_hour_then_nothing_repeats(self):
        self.read(60, NOON)
        self.alerts.change({"set": "quiet", "value": True}, NOON)
        self.read(8, NOON + 300)
        self.assertEqual(self.kinds(), [])
        self.read(8, NOON + HOUR + 1)
        self.assertEqual(self.kinds(), [])
        self.read(4, NOON + HOUR + 300)
        self.assertEqual(self.kinds(), ["low"])

    def test_quiet_night(self):
        self.alerts.change({"set": "night", "value": True}, NOON)
        self.assertEqual([self.alerts.quiet(NOON + hours * HOUR) for hours in (0, 9, 10, 19, 20)],
                         [False, False, True, True, False])

    def test_damaged_file_and_bad_orders(self):
        self.path.parent.mkdir()
        self.path.write_text(json.dumps({"settings": {"low": "oui", "levels": [7], "done": False}, "seen": {"x": 3}}), "utf-8")
        again = self.new()
        self.assertEqual((again.settings["low"], again.settings["levels"], again.settings["done"], again.seen),
                         (True, [25, 10, 5], False, {}))
        for order in ({"set": "quiet_until", "value": 9e12}, {"set": ["low"], "value": True}, {"set": "level", "level": 7, "value": True}, {}):
            again.change(order, NOON)
        self.assertEqual((again.settings["quiet_until"], again.settings["levels"]), (0, [25, 10, 5]))
        self.path.write_text("{", "utf-8")
        self.assertEqual(self.new().settings["levels"], [25, 10, 5])

    def test_events_expire(self):
        self.alerts.push("done", KEY, "Essai", NOON)
        self.assertEqual(len(self.alerts.state(NOON + 60)["events"]), 1)
        self.assertEqual(self.alerts.state(NOON + 200)["events"], [])


if __name__ == "__main__":
    unittest.main()
