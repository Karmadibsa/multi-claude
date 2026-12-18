"""Le rapport de diagnostic ne contient ni nom de compte, ni e-mail, ni dossier personnel, ni secret."""
import json
import tempfile
import unittest
from pathlib import Path

import diagnostic

HOME = r"C:\Users\Jeanne Martin"
NAMES = ["Atelier Perso", "Boulot", "zo"]


def clean(text):
    return diagnostic.redact(text, NAMES, HOME)


class RedactionTest(unittest.TestCase):
    def test_account_names_become_numbers(self):
        self.assertEqual(clean("Atelier Perso : non connecté ; Boulot aussi"), "Compte 1 : non connecté ; Compte 2 aussi")

    def test_names_are_whole_words_and_case_insensitive(self):
        self.assertEqual(clean("BOULOT, boulotage"), "Compte 2, boulotage")

    def test_emails(self):
        out = clean("connecté en jeanne.martin+test@exemple.fr puis a@b.co")
        self.assertNotIn("@", out)
        self.assertEqual(out.count("[e-mail masqué]"), 2)

    def test_home_in_every_spelling(self):
        for text in (HOME + r"\AppData\Local\x.log", "C:/Users/Jeanne Martin/data", "C:\\\\Users\\\\Jeanne Martin\\\\data"):
            out = clean(text)
            self.assertIn("%USERPROFILE%", out)
            self.assertNotIn("Jeanne", out)

    def test_any_other_user_folder(self):
        out = diagnostic.redact(r"Erreur dans D:\Users\paul\Desktop\a.py et /home/lea/b.py", [], "")
        self.assertNotIn("paul", out)
        self.assertNotIn("lea", out)
        self.assertEqual(out.count("%USERPROFILE%"), 2)

    def test_tokens_and_cookies(self):
        secrets = [
            "sk-ant-sid01-AbCdEf0123456789xyz",
            "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTYifQ.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV",
            "ghp_abcdefghijklmnopqrstuvwxyz0123456789",
            "0123456789abcdef0123456789abcdef0123",
            "7f9c2b1e-3a4d-4e5f-8a6b-1c2d3e4f5a6b",
        ]
        for secret in secrets:
            self.assertNotIn(secret, clean("erreur " + secret + " fin"), secret)

    def test_key_value_pairs_and_headers(self):
        text = 'Authorization: Bearer abc123def456ghi\nCookie: sessionKey=abcdef; other=1\n{"access_token": "xyz789", "refresh_token":"qrs"}\npassword=hunter2'
        out = clean(text)
        for leak in ("abc123def456ghi", "sessionKey=abcdef", "xyz789", "qrs", "hunter2"):
            self.assertNotIn(leak, out)
        self.assertIn('"access_token": "[secret masqué]"', out)

    def test_harmless_text_is_untouched(self):
        text = "Relevé à 12:30, 5h : 80 % restants, réseau indisponible"
        self.assertEqual(clean(text), text)

    def test_nested_data_keys_and_values(self):
        data = {"Boulot": [{"mail": "x@y.fr", "dossier": HOME + r"\a"}], "n": 3}
        out = json.dumps(diagnostic.redact_data(data, NAMES, HOME), ensure_ascii=False)
        for leak in ("Boulot", "x@y.fr", "Jeanne"):
            self.assertNotIn(leak, out)
        self.assertIn("Compte 2", out)


class ReportTest(unittest.TestCase):
    def facts(self):
        return {
            "multi_claude": "3.5.0", "windows": "Windows-11", "python": "3.9.1",
            "applications": [{"nom": "Claude", "installee": True, "version": "1.2.3.4", "ouverte": True, "comptes": 2},
                             {"nom": "Codex", "installee": False, "version": "", "ouverte": False, "comptes": 0}],
            "comptes": [{"nom": "Compte 1", "application": "Claude", "dernier_releve": "2026-12-18 10:00:00",
                         "erreur": "login Atelier Perso à jeanne@exemple.fr dans " + HOME + r"\x", "cause": "connexion", "conseil": ""}],
            "moteur": {"etat": "actif"},
            "fichiers": [{"fichier": "Boulot.json", "octets": 2048}],
        }

    def test_report_is_redacted_before_render(self):
        text = diagnostic.render(diagnostic.build(self.facts(), NAMES, HOME, now=0))
        for leak in ("Atelier", "Boulot", "jeanne", "Jeanne", "Martin"):
            self.assertNotIn(leak, text)
        self.assertIn("%USERPROFILE%", text)
        self.assertEqual(json.loads(text)["multi_claude"], "3.5.0")

    def test_summary(self):
        joined = "\n".join(diagnostic.summary(diagnostic.build(self.facts(), NAMES, HOME, now=0)))
        self.assertIn("Codex : absente", joined)
        self.assertIn("Claude 1.2.3.4 : ouverte, 2 compte(s)", joined)
        self.assertIn("Moteur : actif", joined)
        self.assertIn("2.0 Ko", joined)

    def test_causes(self):
        self.assertEqual(diagnostic.cause("")[0], "")
        self.assertEqual(diagnostic.cause("network unavailable")[0], "réseau")
        self.assertEqual(diagnostic.cause("not signed in")[0], "connexion")
        self.assertEqual(diagnostic.cause("whatever", installed=False)[0], "application absente")
        self.assertEqual(diagnostic.cause("unexpected format")[0], "incompatibilité")

    def test_size_of_lists_files_only(self):
        with tempfile.TemporaryDirectory() as folder:
            (Path(folder) / "a.json").write_bytes(b"12345")
            (Path(folder) / "sub").mkdir()
            self.assertEqual(diagnostic.size_of(Path(folder)), [{"fichier": "a.json", "octets": 5}])
        self.assertEqual(diagnostic.size_of(Path("n'existe-pas")), [])


if __name__ == "__main__":
    unittest.main()
