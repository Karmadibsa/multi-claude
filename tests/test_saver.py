"""Mode économie : cadences du moteur selon la batterie ou le choix de l'utilisateur. Aucun processus réel n'est touché."""
from __future__ import annotations

import time
import unittest


class SaverTests(unittest.TestCase):
    def setUp(self) -> None:
        import backend  # importé ici : son import règle le dossier des données
        self.module = backend
        self.backend = backend.Backend(lambda line: None)
        self.addCleanup(self.backend.actions.shutdown)

    def test_normal_pace_is_unchanged(self) -> None:
        self.assertEqual(self.module.pace(False), {"activity": 2, "scan": 15, "quota": 300})

    def test_saving_pace_is_slower_everywhere(self) -> None:
        normal, saving = self.module.pace(False), self.module.pace(True)
        for name in normal:
            self.assertGreater(saving[name], normal[name])
        self.assertTrue(5 <= saving["activity"] <= 6)
        self.assertEqual(saving["scan"], 45)

    def test_order_switches_pace_and_antigravity_reading(self) -> None:
        self.backend.command({"do": "saver", "value": True})
        self.assertTrue(self.backend.saving)
        self.assertEqual(self.backend.pace("scan"), 45)
        self.assertEqual(self.backend.agy.every, self.module.SAVING_QUOTA_SECONDS)
        self.backend.command({"do": "saver", "value": False})
        self.assertFalse(self.backend.saving)
        self.assertEqual(self.backend.agy.every, self.module.QUOTA_SECONDS)

    def test_scan_and_fetch_use_the_current_pace(self) -> None:
        self.backend.saving = True
        before = time.monotonic()
        self.backend.next_scan = 0.0
        self.backend.fetching = True  # fetch() s'arrête tout de suite : seule l'échéance du scan se vérifie ici
        self.backend.instances = lambda: {}
        self.backend.scan()
        self.assertGreaterEqual(self.backend.next_scan, before + 45)

    def test_leaving_saving_pulls_deadlines_back(self) -> None:
        self.backend.set_saving(True)
        self.backend.next_scan = time.monotonic() + 45
        self.backend.set_saving(False)
        self.assertLessEqual(self.backend.next_scan, time.monotonic() + 15)

    def test_state_tells_the_island_what_is_applied(self) -> None:
        self.backend.set_saving(True)
        self.assertIs(self.backend.state()["saving"], True)


if __name__ == "__main__":
    unittest.main()
