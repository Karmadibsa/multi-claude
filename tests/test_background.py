"""Accounts left running without a window are closed for good, unless a session is working. No real process is touched."""
from __future__ import annotations

import tempfile
import unittest
from pathlib import Path
from unittest import mock

import activity

KEY = ("claude", "Perso")
backend_module = None


class ReapTests(unittest.TestCase):
    def setUp(self) -> None:
        import backend  # importé ici, comme dans test_updates : son import règle le dossier des données
        global backend_module
        backend_module = backend
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.backend = backend_module.Backend(lambda line: None)
        self.addCleanup(self.backend.actions.shutdown)
        self.backend.options_file = Path(folder.name) / "options.json"
        self.backend.close_hidden = True
        self.backend.agy.pids = []
        self.backend.running = {KEY: [10, 11]}
        self.closed: list[tuple] = []
        self.backend.close_background = self.closed.append

    def test_hidden_and_idle_long_enough_is_closed_once(self) -> None:
        self.backend.reap(set(), 0)
        self.backend.reap(set(), backend_module.HIDDEN_SECONDS - 1)
        self.assertEqual(self.closed, [])
        self.backend.reap(set(), backend_module.HIDDEN_SECONDS)
        self.assertEqual(self.closed, [KEY])

    def test_a_visible_window_resets_the_wait(self) -> None:
        self.backend.reap(set(), 0)
        self.backend.reap({11}, 60)
        self.backend.reap(set(), backend_module.HIDDEN_SECONDS + 1)
        self.assertEqual(self.closed, [])

    def test_a_working_or_waiting_session_keeps_it_open(self) -> None:
        for counts in ({"busy": 1}, {"waiting": 1}):
            with self.subTest(counts=counts):
                self.backend.work = {KEY: counts}
                self.backend.reap(set(), 0)
                self.backend.reap(set(), backend_module.HIDDEN_SECONDS * 3)
                self.assertEqual(self.closed, [])

    def test_the_setting_turns_it_off_and_is_saved(self) -> None:
        self.backend.command({"do": "close_hidden", "value": False})
        self.backend.reap(set(), 0)
        self.backend.reap(set(), backend_module.HIDDEN_SECONDS * 3)
        self.assertEqual(self.closed, [])
        self.assertEqual(self.backend.load_options(), {"close_hidden": False})

    def test_antigravity_counts_too(self) -> None:
        self.backend.running = {}
        self.backend.agy.pids = [42]
        self.backend.reap(set(), 0)
        self.backend.reap(set(), backend_module.HIDDEN_SECONDS)
        self.assertEqual(self.closed, [backend_module.AGY])


class AntigravityWorkTests(unittest.TestCase):
    def test_a_conversation_written_just_now_means_busy(self) -> None:
        import os
        import time
        with tempfile.TemporaryDirectory() as folder:
            agy = activity.Antigravity(folder, Path(folder) / "cache.json")
            agy.conversations = Path(folder)
            (Path(folder) / "a.db").write_bytes(b"x")
            old = Path(folder) / "b.db"
            old.write_bytes(b"x")
            os.utime(old, (time.time() - 600, time.time() - 600))
            self.assertEqual(agy.busy(), 0)  # fermé : rien n'est lu
            agy.pids = [1]
            self.assertEqual(agy.busy(), 1)
            self.assertEqual(agy.busy(time.time() + agy.WRITING + 1), 0)

    def test_antigravity_work_reaches_its_card_and_alerts(self) -> None:
        import backend
        engine = backend.engine
        server = backend.Backend(lambda line: None)
        self.addCleanup(server.actions.shutdown)
        server.agy.pids = [1]
        server.work = {backend.AGY: {"busy": 1, "waiting": 0, "idle": 0}}
        self.assertEqual(server.antigravity()["busy"], 1)
        server.agy.pids = []
        self.assertEqual(server.antigravity()["busy"], 0)


class WindowTests(unittest.TestCase):
    def test_reads_this_desktop_without_error(self) -> None:
        shown = activity.windowed()
        self.assertIsInstance(shown, set)
        self.assertTrue(all(isinstance(pid, int) for pid in shown))


if __name__ == "__main__":
    unittest.main()
