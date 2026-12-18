"""Restarting one account and relaunching after an update. Fake processes only: nothing real is closed or opened."""
from __future__ import annotations

import unittest
from unittest import mock

import engine
import relaunch


class World:
    """A fake machine: profile name -> pids, plus the main-instance pids."""

    def __init__(self, profiles: dict[str, list[int]], main: list[int] | None = None, stubborn: bool = False) -> None:
        self.profiles, self.main, self.stubborn = profiles, main or [], stubborn
        self.killed: list[int] = []
        self.launched: list[str | None] = []
        self.never_reopens = False

    def running(self, app=None):
        return {k: list(v) for k, v in self.profiles.items()}, list(self.main)

    def kill(self, pids):
        self.killed += pids
        if not self.stubborn:
            for name in list(self.profiles):
                self.profiles[name] = [p for p in self.profiles[name] if p not in pids]
                if not self.profiles[name]:
                    del self.profiles[name]
            self.main = [p for p in self.main if p not in pids]
        return len(pids)

    def launch(self, name):
        def go():
            self.launched.append(name)
            if not self.never_reopens:
                if name is None:
                    self.main = [900]
                else:
                    self.profiles[name] = [900 + len(self.launched)]
        return go

    def patch(self):
        stack = [mock.patch.object(engine, "running_instances", self.running),
                 mock.patch.object(engine, "_kill_pids", self.kill),
                 mock.patch.object(engine, "main_codex_profile", lambda *a, **k: "Shared"),
                 mock.patch.object(engine.time, "sleep", lambda s: None)]
        return stack


class RestartEngineTests(unittest.TestCase):
    def run_restart(self, world, app, names, name, **kw):
        stack = world.patch()
        for patcher in stack:
            patcher.start()
            self.addCleanup(patcher.stop)
        engine.restart_instance(app, names, world.launch(name), wait=0.05, poll=0.01, **kw)

    def test_only_the_target_profile_restarts(self) -> None:
        world = World({"Perso": [1, 2], "Travail": [3]})
        self.run_restart(world, engine.CLAUDE, ["Perso"], "Perso")
        self.assertEqual(world.killed, [1, 2])
        self.assertEqual(world.launched, ["Perso"])
        self.assertEqual(world.profiles["Travail"], [3])

    def test_no_second_process_when_the_old_one_stays(self) -> None:
        world = World({"Perso": [1]}, stubborn=True)
        with self.assertRaisesRegex(RuntimeError, "resté ouvert"):
            self.run_restart(world, engine.CLAUDE, ["Perso"], "Perso")
        self.assertEqual(world.launched, [])

    def test_a_missing_new_process_is_reported(self) -> None:
        world = World({"Perso": [1]})
        world.never_reopens = True
        with self.assertRaisesRegex(RuntimeError, "ne s'est pas rouvert"):
            self.run_restart(world, engine.CLAUDE, ["Perso"], "Perso")

    def test_main_instance_restarts_without_touching_profiles(self) -> None:
        world = World({"Perso": [1]}, main=[7, 8])
        self.run_restart(world, engine.CLAUDE, None, None)
        self.assertEqual(world.killed, [7, 8])
        self.assertEqual(world.launched, [None])
        self.assertEqual(world.profiles, {"Perso": [1]})

    def test_shared_codex_account_is_the_main_window(self) -> None:
        world = World({"Autre": [1]}, main=[7])
        self.run_restart(world, engine.CODEX, ["Shared"], "Shared")
        self.assertEqual(world.killed, [7])
        self.assertEqual(world.launched, ["Shared"])
        self.assertEqual(world.profiles["Autre"], [1])


class RestartBackendTests(unittest.TestCase):
    def setUp(self) -> None:
        import backend
        self.backend = backend.Backend(lambda line: None)
        self.addCleanup(self.backend.actions.shutdown)
        self.backend.agy.pids = []
        self.backend.running = {("claude", "Perso"): [1]}
        self.asked: list[str] = []
        self.answer = True
        self.restarted: list = []
        self.backend.ask = lambda app, name, text, yes: (self.asked.append(text), self.answer)[1]
        self.backend.run_action = lambda app, doing, work: self.outcome(work)
        patcher = mock.patch.object(engine, "restart_instance", lambda *a, **k: self.restarted.append(a[:2]))
        patcher.start()
        self.addCleanup(patcher.stop)

    def outcome(self, work) -> None:
        self.result = work()

    def test_an_idle_account_restarts_without_a_question(self) -> None:
        self.backend.do_restart("claude", "Perso")
        self.assertEqual(self.asked, [])
        self.assertEqual(self.restarted, [(engine.CLAUDE, ["Perso"])])
        self.assertIn("a redémarré", self.result)

    def test_a_busy_or_waiting_session_asks_first(self) -> None:
        for counts in ({"busy": 1}, {"waiting": 1}):
            with self.subTest(counts=counts):
                self.asked.clear(), self.restarted.clear()
                self.backend.work = {("claude", "Perso"): counts}
                self.backend.do_restart("claude", "Perso")
                self.assertEqual(len(self.asked), 1)
                self.assertEqual(len(self.restarted), 1)

    def test_refusing_keeps_everything_open(self) -> None:
        self.backend.work = {("claude", "Perso"): {"busy": 1}}
        self.answer = False
        self.backend.do_restart("claude", "Perso")
        self.assertEqual(self.restarted, [])
        self.assertEqual(self.result, "Annulé")

    def test_a_closed_account_is_not_restarted(self) -> None:
        self.backend.running = {}
        self.backend.do_restart("claude", "Perso")
        self.assertEqual(self.restarted, [])

    def test_antigravity_asks_when_busy_and_stays_open_if_refused(self) -> None:
        self.backend.agy.pids, self.backend.agy.main = [5], [5]
        self.backend.work = {backend_key(): {"busy": 1}}
        self.answer = False
        said: list[str] = []
        self.backend.say = lambda text, level="info": said.append(text)
        with mock.patch("subprocess.run") as run:
            self.backend.restart_antigravity()
        run.assert_not_called()
        self.assertEqual(len(self.asked), 1)
        self.assertEqual(said, ["Annulé"])


def backend_key():
    return ("antigravity", None)


class UpdateTests(unittest.TestCase):
    NEW = r"C:\WindowsApps\Claude_2.0.0.0_x64\app\claude.exe"
    OLD = r"C:\WindowsApps\Claude_1.0.0.0_x64\app\claude.exe"

    def started(self):
        tracker = relaunch.Relaunch()
        self.assertEqual(tracker.changed("claude", self.OLD, 0), [])
        tracker.seen("claude", {"Perso", "Travail", None}, 1)
        return tracker

    def test_after_an_update_only_the_open_accounts_are_offered(self) -> None:
        tracker = self.started()
        tracker.seen("claude", set(), 20)  # the update closed everything
        self.assertTrue(tracker.pending("claude"))
        self.assertEqual(tracker.changed("claude", self.NEW, 25), [None, "Perso", "Travail"])

    def test_a_closed_account_before_the_update_is_not_offered(self) -> None:
        tracker = self.started()
        tracker.seen("claude", {"Travail", None}, 10)  # Perso closed by hand
        tracker.seen("claude", set(), 2000)  # much later, an update closes the rest
        self.assertEqual(tracker.changed("claude", self.NEW, 2005), [None, "Travail"])

    def test_closing_or_crashing_without_an_update_offers_nothing_and_never_loops(self) -> None:
        tracker = self.started()
        tracker.seen("claude", set(), 10)
        for tick in range(5):
            self.assertEqual(tracker.changed("claude", self.OLD, 11 + tick), [])

    def test_the_offer_is_made_once_per_update(self) -> None:
        tracker = self.started()
        tracker.seen("claude", set(), 10)
        self.assertEqual(len(tracker.changed("claude", self.NEW, 11)), 3)
        self.assertEqual(tracker.changed("claude", self.NEW, 12), [])

    def test_an_update_in_progress_waits(self) -> None:
        tracker = self.started()
        tracker.seen("claude", set(), 10)
        self.assertEqual(tracker.changed("claude", None, 11), [])
        self.assertEqual(len(tracker.changed("claude", self.NEW, 12)), 3)

    def test_an_account_that_is_back_is_not_offered(self) -> None:
        tracker = self.started()
        tracker.seen("claude", set(), 10)
        tracker.seen("claude", {"Perso"}, 12)
        self.assertEqual(tracker.changed("claude", self.NEW, 13), [None, "Travail"])

    def test_apps_are_independent(self) -> None:
        tracker = self.started()
        tracker.changed("codex", r"C:\Codex_1\app\codex.exe", 0)
        tracker.seen("codex", {"A"}, 1)
        tracker.seen("claude", set(), 10)
        self.assertEqual(tracker.changed("codex", r"C:\Codex_2\app\codex.exe", 11), [])


if __name__ == "__main__":
    unittest.main()
