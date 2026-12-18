"""Sauvegarde des réglages : aller-retour, fichier abîmé, valeurs inconnues, aucun secret lu, retour arrière."""
import builtins
import json
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import backup


class FakeRegistry:
    def __init__(self, values=None, bar=None):
        self.values, self.bar = dict(values or {}), dict(bar or {})
        self.fail_after = None

    def read(self):
        return dict(self.values), dict(self.bar)

    def write(self, values, bar, gone):
        if self.fail_after:  # panne en cours d'écriture, une seule fois : la moitié des valeurs est déjà passée
            self.fail_after = False
            self.values.update(values)
            raise OSError("registre refusé")
        self.values.update(values)
        self.bar.update(bar)
        for name in gone:
            (self.bar if name.startswith("Bar|") else self.values).pop(name[4:] if name.startswith("Bar|") else name, None)


def write(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)


class BackupTest(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.data = self.root / "data"
        self.data.mkdir()
        self.file = self.root / "reglages.json"

    def configure(self):
        (self.data / "labels.json").write_text(json.dumps({"claude|Perso": "Maison", "codex|": "Boulot"}), "utf-8")
        (self.data / "alerts.json").write_text(json.dumps({
            "settings": {"low": False, "night": True, "levels": [25], "muted": ["claude|Perso"], "quiet_until": 99},
            "seen": {"claude|Perso||5h": {"low": 5, "resets": 1}}}), "utf-8")
        (self.data / "options.json").write_text(json.dumps({"close_hidden": False}), "utf-8")
        return FakeRegistry({"Style": "glass", "Glass": 2, "Tones": 0, "Center": 480, "Announced": "3.5.0"}, {"claude|Perso": "always"})

    def test_round_trip_on_a_clean_install(self):
        source = self.configure()
        backup.export(self.data, source, "3.5.0", self.file)
        document = json.loads(self.file.read_text("utf-8"))
        self.assertEqual((document["format"], document["version"]), (backup.FORMAT, 1))
        clean = tempfile.TemporaryDirectory()
        self.addCleanup(clean.cleanup)
        data, target = Path(clean.name), FakeRegistry()
        todo, notes, text = backup.preview(data, target, self.file)
        self.assertEqual(notes, [])
        self.assertIn("Restaurer", text)
        backup.apply(data, target, todo, write)
        self.assertEqual(target.values, {"Style": "glass", "Glass": 2, "Tones": 0, "Center": 480})
        self.assertEqual(target.bar, {"claude|Perso": "always"})
        self.assertEqual(backup.collect(data, target), backup.collect(self.data, source))

    def test_nothing_secret_or_transient_is_exported(self):
        self.configure()
        (self.data / "usage_cache.json").write_text("JETON-SECRET", "utf-8")
        backup.export(self.data, self.configure(), "3.5.0", self.file)
        text = self.file.read_text("utf-8")
        for forbidden in ("JETON-SECRET", "seen", "quiet_until", "Announced", "resets"):
            self.assertNotIn(forbidden, text)

    def test_no_secret_file_is_read(self):
        registry = self.configure()
        for secret in ("usage_cache.json", "quota-history.jsonl", "antigravity.json", "cookies.sqlite", "token.txt"):
            (self.data / secret).write_text("SECRET", "utf-8")
        (self.data / "ClaudeProfiles").mkdir()
        (self.data / "ClaudeProfiles" / "Cookies").write_text("SECRET", "utf-8")
        opened = []
        real_open = builtins.open
        real_read_text, real_read_bytes = Path.read_text, Path.read_bytes

        def spy_open(path, *args, **kwargs):
            opened.append(Path(path).name)
            return real_open(path, *args, **kwargs)

        def spy_text(path, *args, **kwargs):
            opened.append(path.name)
            return real_read_text(path, *args, **kwargs)

        def spy_bytes(path):
            opened.append(path.name)
            return real_read_bytes(path)

        with mock.patch.object(builtins, "open", spy_open), mock.patch.object(Path, "read_text", spy_text), \
                mock.patch.object(Path, "read_bytes", spy_bytes):
            backup.export(self.data, registry, "3.5.0", self.file)
            todo, _, _ = backup.preview(self.data, FakeRegistry(), self.file)
            backup.apply(self.data, FakeRegistry(), todo, write)
        self.assertTrue(set(opened) <= set(backup.FILES) | {self.file.name, self.file.name + ".tmp"}, opened)
        self.assertNotIn("SECRET", self.file.read_text("utf-8"))

    def test_corrupted_or_foreign_file_changes_nothing(self):
        registry = FakeRegistry({"Style": "white"})
        cases = [b"{pas du json", b"[]", json.dumps({"format": "autre", "version": 1}).encode(),
                 json.dumps({"format": backup.FORMAT, "version": "1"}).encode(),
                 json.dumps({"format": backup.FORMAT, "version": 0}).encode(),
                 json.dumps({"format": backup.FORMAT, "version": 99, "registry": {"Style": "black"}}).encode()]
        for content in cases:
            self.file.write_bytes(content)
            with self.assertRaises(backup.Refused):
                backup.preview(self.data, registry, self.file)
        with self.assertRaises(backup.Refused):
            backup.preview(self.data, registry, self.root / "absent.json")
        self.assertEqual(registry.values, {"Style": "white"})
        self.assertEqual(list(self.data.iterdir()), [])

    def test_unknown_and_invalid_values_are_ignored_with_a_message(self):
        self.file.write_text(json.dumps({"format": backup.FORMAT, "version": 1, "extra": 1,
            "registry": {"Style": "neon", "Glass": 9, "Tones": True, "Speed": 2, "Evil": 1},
            "bar": {"claude|Perso": "sometimes", "autre|x": "always", "codex|Pro": "never"},
            "labels": {"claude|Perso": "x" * 41, "claude|Ok": "Nom"},
            "alerts": {"low": "oui", "night": True, "quiet_until": 5, "levels": [3]},
            "options": {"close_hidden": 1, "secret": "x"}}), "utf-8")
        wanted, notes = backup.load(self.file)
        self.assertEqual(wanted["registry"], {"Speed": 2})
        self.assertEqual(wanted["bar"], {"codex|Pro": "never"})
        self.assertEqual(wanted["labels"], {"claude|Ok": "Nom"})
        self.assertEqual(wanted["alerts"], {"night": True})
        self.assertEqual(wanted["options"], {})
        self.assertGreaterEqual(len(notes), 12)
        self.assertTrue(all("ignoré" in note for note in notes))

    def test_preview_lists_only_real_changes_and_refuses_when_identical(self):
        registry = self.configure()
        backup.export(self.data, registry, "3.5.0", self.file)
        with self.assertRaises(backup.Refused):
            backup.preview(self.data, registry, self.file)
        registry.values["Glass"] = 0
        todo, _, text = backup.preview(self.data, registry, self.file)
        self.assertEqual(todo, [("registry", "Glass", 2)])
        self.assertIn("Glass : 2", text)

    def test_merge_keeps_other_labels_and_alert_history(self):
        self.configure()
        self.file.write_text(json.dumps({"format": backup.FORMAT, "version": 1, "labels": {"claude|Perso": "Nouveau"},
                                         "alerts": {"low": True}}), "utf-8")
        todo, _, _ = backup.preview(self.data, FakeRegistry(), self.file)
        backup.apply(self.data, FakeRegistry(), todo, write)
        self.assertEqual(json.loads((self.data / "labels.json").read_text("utf-8")), {"claude|Perso": "Nouveau", "codex|": "Boulot"})
        saved = json.loads((self.data / "alerts.json").read_text("utf-8"))
        self.assertTrue(saved["settings"]["low"])
        self.assertEqual(saved["settings"]["quiet_until"], 99)
        self.assertIn("claude|Perso||5h", saved["seen"])

    def test_failure_midway_rolls_everything_back(self):
        registry = self.configure()
        before_labels = (self.data / "labels.json").read_bytes()
        self.file.write_text(json.dumps({"format": backup.FORMAT, "version": 1, "registry": {"Glass": 0, "Speed": 2},
                                         "labels": {"claude|Perso": "Autre"}}), "utf-8")
        todo, _, _ = backup.preview(self.data, registry, self.file)
        registry.fail_after = True
        snapshot = dict(registry.values)
        with self.assertRaises(OSError):
            backup.apply(self.data, registry, todo, write)
        self.assertEqual(registry.values, snapshot)
        self.assertEqual((self.data / "labels.json").read_bytes(), before_labels)

    def test_snapshot_then_undo_restores_previous_settings(self):
        registry = self.configure()
        original = backup.collect(self.data, registry)
        self.file.write_text(json.dumps({"format": backup.FORMAT, "version": 1, "registry": {"Glass": 0},
                                         "labels": {"claude|Perso": "Autre"}}), "utf-8")
        todo, _, _ = backup.preview(self.data, registry, self.file)
        backup.snapshot(self.data, registry, "3.5.0")
        backup.apply(self.data, registry, todo, write)
        self.assertNotEqual(backup.collect(self.data, registry), original)
        todo, _, _ = backup.preview(self.data, registry, backup.latest(self.data))
        backup.apply(self.data, registry, todo, write)
        self.assertEqual(backup.collect(self.data, registry), original)

    def test_only_last_snapshots_are_kept(self):
        registry = self.configure()
        folder = self.data / "sauvegardes"
        folder.mkdir()
        for day in range(1, 9):
            (folder / f"avant-restauration-2026010{day}-000000.json").write_text("{}", "utf-8")
        backup.snapshot(self.data, registry, "3.5.0")
        self.assertEqual(len(list(folder.glob("avant-restauration-*.json"))), backup.KEPT)

    def test_old_version_is_migrated(self):
        self.file.write_text(json.dumps({"format": backup.FORMAT, "version": 1, "registry": {"Glass": 3}}), "utf-8")
        with mock.patch.object(backup, "VERSION", 2), mock.patch.dict(backup.MIGRATIONS, {
                1: lambda doc: {**doc, "version": 2, "registry": {"Speed": doc["registry"]["Glass"] - 1}}}):
            wanted, _ = backup.load(self.file)
        self.assertEqual(wanted["registry"], {"Speed": 2})
        with mock.patch.object(backup, "VERSION", 2):  # migration manquante : refus, pas de plantage
            with self.assertRaises(backup.Refused):
                backup.load(self.file)


if __name__ == "__main__":
    unittest.main()
