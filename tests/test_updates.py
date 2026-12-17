"""Release updates: version choice, refused archives, network failures, and the file swap."""
from __future__ import annotations

import hashlib
import io
import os
import tempfile
import unittest
from contextlib import ExitStack
from pathlib import Path
from unittest import mock
from urllib.error import URLError
from zipfile import ZipFile

import engine

REPO = "https://github.com/Karmadibsa/multi-claude"


def _release(tag: str, **more) -> dict:
    return {"tag_name": tag, "assets": [{"name": f"Multi-Claude-{tag}.zip"}], **more}


def _files(version: str = "3.1.0") -> dict[str, str]:
    files = {f"Multi-Claude/{name}": f"new {name}" for name in engine._ZIP_REQUIRED}
    files["Multi-Claude/engine.py"] = f'MANAGER_VERSION = "{version}"\n'
    files["Multi-Claude/docs/ilot.png"] = "new image"
    return files


def _zip(files: dict[str, str]) -> bytes:
    buffer = io.BytesIO()
    with ZipFile(buffer, "w") as archive:
        for name, content in files.items():
            archive.writestr(name, content)
    return buffer.getvalue()


class VersionTests(unittest.TestCase):
    def check(self, answer) -> tuple[str, str] | None:
        with (mock.patch.object(engine, "_is_checkout", return_value=False),
              mock.patch.object(engine, "MANAGER_VERSION", "3.0.0"),
              mock.patch.object(engine, "_github_data", return_value=answer)):
            return engine.check_update()

    def test_offers_the_newest_stable_release_of_the_fork(self) -> None:
        releases = [_release("v3.0.9"), _release("v3.0.10"), _release("v4.0.0", draft=True),
                    _release("v5.0.0", prerelease=True), {"tag_name": "v6.0.0", "assets": []},
                    {"tag_name": "v7.0.0", "assets": [{"name": "ai-multi-instance-v7.0.0-windows.zip"}]}]
        self.assertEqual(self.check(releases), ("Version v3.0.10", f"{REPO}/releases/tag/v3.0.10"))

    def test_same_or_older_version_is_not_offered(self) -> None:
        self.assertIsNone(self.check([_release("v3.0.0"), _release("v2.1.0")]))

    def test_invalid_answers_are_ignored(self) -> None:
        for answer in (None, {}, {"message": "rate limit"}, "oops", [None, 3, "x"],
                       [{"tag_name": 4}], [{"tag_name": "v9.0.0", "assets": "x"}],
                       [{"tag_name": "v9.0.0", "assets": [None]}], [_release("v9")]):
            with self.subTest(answer=answer):
                self.assertIsNone(self.check(answer))

    def test_network_failure_and_bad_json_are_silent(self) -> None:
        for failure in ({"side_effect": URLError("offline")}, {"return_value": io.BytesIO(b"<html>")}):
            with (self.subTest(failure=failure),
                  mock.patch.object(engine, "_is_checkout", return_value=False),
                  mock.patch.object(engine.urllib.request, "urlopen", **failure)):
                self.assertIsNone(engine.check_update())

    def test_upstream_is_never_queried(self) -> None:
        self.assertNotEqual(engine.UPSTREAM_REPO, engine._GITHUB_REPO)
        with mock.patch.object(engine.urllib.request, "urlopen", side_effect=URLError("x")) as opened:
            engine._github_data("releases")
        self.assertIn("/repos/Karmadibsa/multi-claude/", opened.call_args.args[0].full_url)


class InstallTests(unittest.TestCase):
    def setUp(self) -> None:
        stack = ExitStack()
        self.addCleanup(stack.close)
        self.root = Path(stack.enter_context(tempfile.TemporaryDirectory()))
        self.old = {name: f"old {name}" for name in engine._ZIP_REQUIRED}
        self.old.update({"ClaudeProfiles/me/session": "claude", "CodexProfiles/me/auth": "codex",
                         "data/state.json": "settings"})
        for name, content in self.old.items():
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(content, encoding="utf-8")
        stack.enter_context(mock.patch.object(engine, "CODE_DIR", self.root))
        stack.enter_context(mock.patch.object(engine, "MANAGER_VERSION", "3.0.0"))

    def snapshot(self) -> dict[str, str]:
        return {path.relative_to(self.root).as_posix(): path.read_text(encoding="utf-8")
                for path in self.root.rglob("*") if path.is_file()}

    def install(self, content: bytes, download=None, **asset) -> None:
        release = _release("v3.1.0")
        release["assets"][0].update({
            "browser_download_url": f"{REPO}/releases/download/v3.1.0/Multi-Claude-v3.1.0.zip",
            "digest": "sha256:" + hashlib.sha256(content).hexdigest(), **asset})
        with (mock.patch.object(engine, "_github_data", return_value=[release]),
              mock.patch.object(engine.urllib.request, "urlopen",
                                side_effect=download or (lambda *a, **k: io.BytesIO(content)))):
            engine.apply_update()

    def refused(self, content: bytes, **more) -> None:
        with self.assertRaises(RuntimeError):
            self.install(content, **more)
        self.assertEqual(self.snapshot(), self.old)
        self.assertEqual(sorted(p.name for p in self.root.glob(".update-*")), [])

    def test_replaces_program_files_and_keeps_profiles_and_the_old_version(self) -> None:
        self.install(_zip(_files()))
        after = self.snapshot()
        self.assertEqual(after["backend.py"], "new backend.py")
        self.assertEqual(after["docs/ilot.png"], "new image")
        for name, content in self.old.items():
            user = name.split("/")[0] in engine._USER_DIRS
            self.assertEqual(after[name if user else f"previous-version/{name}"], content)
        self.assertEqual(list(self.root.glob(".update-*")), [])

    def test_incomplete_or_hostile_archives_change_nothing(self) -> None:
        missing = _files()
        del missing["Multi-Claude/backend.py"]
        cases = {"missing file": _zip(missing), "truncated": _zip(_files())[:200], "not a zip": b"oops",
                 "wrong version": _zip(_files("3.0.0"))}
        for name in ("Multi-Claude/data/state.json", "Multi-Claude/claudeprofiles/me/session",
                     "Multi-Claude/CodexProfiles./me/auth", "Multi-Claude/CLAUDE~1/me/session",
                     "Multi-Claude/../outside", "Multi-Claude/a\\..\\data", "Multi-Claude/C:/x",
                     "Multi-Claude/BACKEND.py", "outside.py"):
            cases[name] = _zip({**_files(), name: "evil"})
        for case, content in cases.items():
            with self.subTest(case=case):
                self.refused(content)

    def test_network_failure_or_unverified_download_changes_nothing(self) -> None:
        content = _zip(_files())
        self.refused(content, download=URLError("offline"))
        self.refused(content, digest="sha256:" + "0" * 64)
        self.refused(content, digest=None)
        self.refused(content, browser_download_url="https://example.com/Multi-Claude-v3.1.0.zip")

    def test_a_file_that_cannot_be_replaced_restores_everything(self) -> None:
        replace = os.replace

        def locked(source, target):
            if Path(target) == self.root / "usage.py" and "files" in Path(source).parts:
                raise PermissionError("locked")
            replace(source, target)

        with mock.patch.object(engine.os, "replace", side_effect=locked):
            self.refused(_zip(_files()))
        self.assertFalse((self.root / "docs" / "ilot.png").exists())


class IslandTests(unittest.TestCase):
    """What the island shows, and that nothing is installed without the user's click."""

    def setUp(self) -> None:
        import backend
        self.backend = backend.Backend(lambda line: None)
        self.error = backend.update_error

    def drain(self) -> None:
        self.backend.actions.shutdown(wait=True)
        while not self.backend.messages.empty():
            self.backend.handle(*self.backend.messages.get())

    def test_a_source_copy_is_told_but_never_installs(self) -> None:
        with (mock.patch.object(engine, "_github_data", return_value=[_release("v99.0.0")]),
              mock.patch.object(engine, "_is_checkout", return_value=True)):
            self.assertEqual(engine.newest_release(), ("99.0.0", f"{REPO}/releases/tag/v99.0.0", False))

    def test_a_known_version_survives_a_network_failure(self) -> None:
        self.backend.handle("release", ("99.0.0", "url", True))
        self.backend.handle("release", None)
        self.assertEqual(self.backend.update, {"version": "99.0.0", "url": "url", "auto": True, "step": ""})

    def test_installs_only_on_demand_and_only_once(self) -> None:
        with mock.patch.object(engine, "apply_release_update") as apply:
            self.backend.command({"do": "update"})  # nothing to install yet
            self.backend.handle("release", ("99.0.0", "url", False))
            self.backend.command({"do": "update"})  # this copy cannot
            apply.assert_not_called()
            self.backend.handle("release", ("99.0.0", "url", True))
            apply.assert_not_called()
            self.backend.command({"do": "update"})
            self.backend.command({"do": "update"})
            self.drain()
        apply.assert_called_once_with()
        self.assertEqual(self.backend.update["step"], "ready")

    def test_a_failure_is_explained_and_can_be_retried(self) -> None:
        self.backend.handle("release", ("99.0.0", "url", True))
        with mock.patch.object(engine, "apply_release_update", side_effect=RuntimeError("The download failed. Nothing was changed.")):
            self.backend.command({"do": "update"})
            self.drain()
        self.assertEqual(self.backend.update["step"], "")
        self.assertEqual(self.backend.status["level"], "error")
        self.assertIn("Rien n'a changé", self.backend.status["text"])
        self.assertEqual(self.error("An earlier update stopped midway."), "An earlier update stopped midway.")
