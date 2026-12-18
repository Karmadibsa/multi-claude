"""Sauvegarde et restauration des réglages de Multi-Claude, dans un seul fichier JSON versionné.

Sont sauvegardés : les réglages de l'îlot (registre HKCU\\Software\\MultiClaude), les noms d'affichage des comptes,
les réglages d'alerte (sans les alertes déjà signalées) et data/options.json.
Ne sont JAMAIS lus ni écrits : connexions, jetons, cookies, sessions, contenu des profils, historique des quotas.
Seuls les trois fichiers listés dans FILES sont ouverts, et chaque valeur est contrôlée une par une.
"""
from __future__ import annotations

import json
import time
from pathlib import Path

import alerts

FORMAT = "multi-claude-reglages"
VERSION = 1
FILES = ("labels.json", "alerts.json", "options.json")  # les seuls fichiers de data/ que ce module ouvre
KEPT = 5                                                 # sauvegardes automatiques gardées avant restauration
APPS = ("claude", "codex", "antigravity")

# Réglages du registre : nom -> (genre, valeurs permises). « Announced » n'est pas un réglage, c'est un état.
REGISTRY = {
    "Overlay": ("int", range(0, 2)), "Expand": ("int", range(0, 4)), "Glass": ("int", range(0, 4)),
    "Motion": ("int", range(0, 4)), "Speed": ("int", range(0, 3)), "Tones": ("int", range(0, 2)),
    "Sessions": ("int", range(0, 2)), "HideFullscreen": ("int", range(0, 2)), "Center": ("int", range(0, 1001)),
    "Style": ("str", ("black", "white", "glass", "blue", "violet", "rose", "green")),
}
OPTIONS = {"close_hidden": bool}
NAMES = {"registry": "réglages de l'îlot", "bar": "présence des comptes dans l'îlot", "labels": "noms des comptes",
         "alerts": "alertes", "options": "options"}

# Migrations : MIGRATIONS[n] transforme un document de version n en version n + 1.
MIGRATIONS: dict = {}


def account_key(key) -> bool:
    app, _, name = key.partition("|") if isinstance(key, str) else ("", "", "")
    return app in APPS and len(key) <= 120 and all(c >= " " for c in key) and (app != "antigravity" or name == "")


# --- Registre Windows --- #
class WinRegistry:
    """Lit et écrit seulement HKCU\\Software\\MultiClaude et sa sous-clé Bar."""
    PATH = r"Software\MultiClaude"

    def read(self) -> tuple[dict, dict]:
        import winreg
        values, bar = {}, {}
        for path, target in ((self.PATH, values), (self.PATH + r"\Bar", bar)):
            try:
                with winreg.OpenKey(winreg.HKEY_CURRENT_USER, path) as key:
                    for index in range(winreg.QueryInfoKey(key)[1]):
                        name, value, _ = winreg.EnumValue(key, index)
                        target[name] = value
            except OSError:
                pass
        return values, bar

    def write(self, values: dict, bar: dict, gone: list) -> None:
        """values et bar : à écrire ; gone : réglages de l'îlot (« Bar|compte » pour la présence) à supprimer."""
        import winreg
        with winreg.CreateKey(winreg.HKEY_CURRENT_USER, self.PATH) as key:
            for name, value in values.items():
                winreg.SetValueEx(key, name, 0, winreg.REG_DWORD if isinstance(value, int) else winreg.REG_SZ, value)
            for name in gone:
                if not name.startswith("Bar|"):
                    self._delete(key, name)
        with winreg.CreateKey(winreg.HKEY_CURRENT_USER, self.PATH + r"\Bar") as key:
            for name, value in bar.items():
                winreg.SetValueEx(key, name, 0, winreg.REG_SZ, value)
            for name in gone:
                if name.startswith("Bar|"):
                    self._delete(key, name[4:])

    @staticmethod
    def _delete(key, name: str) -> None:
        import winreg
        try:
            winreg.DeleteValue(key, name)
        except OSError:
            pass


# --- Lecture des réglages actuels --- #
def _json(path: Path):
    try:
        return json.loads(path.read_text("utf-8"))
    except (OSError, ValueError):
        return None


def clean(section: str, raw, notes: list[str] | None = None):
    """Ne garde de `raw` que les valeurs connues et valides ; chaque rejet s'ajoute à `notes`."""
    notes = notes if notes is not None else []
    if not isinstance(raw, dict):
        if raw is not None:
            notes.append(f"« {NAMES[section]} » est illisible : ignoré.")
        return {}
    kept = {}
    for name, value in raw.items():
        if section == "registry":
            rule = REGISTRY.get(name)
            ok = bool(rule) and (
                (rule[0] == "int" and isinstance(value, int) and not isinstance(value, bool) and value in rule[1])
                or (rule[0] == "str" and value in rule[1]))
        elif section == "bar":
            ok = account_key(name) and value in ("always", "never")
        elif section == "labels":
            ok = account_key(name) and isinstance(value, str) and 0 < len(value.strip()) <= 40 and value.isprintable()
        elif section == "alerts":
            ok = name != "quiet_until" and alerts.valid_setting(name, value)
        else:
            ok = name in OPTIONS and isinstance(value, OPTIONS[name])
        if ok:
            kept[name] = value
        else:
            shown = name if len(str(name)) <= 30 else str(name)[:30] + "…"
            notes.append(f"{NAMES[section]} : « {shown} » est inconnu ou invalide, ignoré.")
    return kept


def collect(data: Path, registry) -> dict:
    """Les réglages actuels, dans le format du fichier. N'ouvre que FILES et le registre de Multi-Claude."""
    values, bar = registry.read()
    saved = _json(data / "alerts.json")
    return {
        "registry": clean("registry", values),
        "bar": clean("bar", bar),
        "labels": clean("labels", _json(data / "labels.json")),
        "alerts": clean("alerts", saved.get("settings") if isinstance(saved, dict) else None),
        "options": clean("options", _json(data / "options.json")),
    }


def export(data: Path, registry, app_version: str, path: Path) -> int:
    """Écrit le fichier de sauvegarde ; renvoie le nombre de réglages sauvegardés."""
    body = collect(data, registry)
    document = {"format": FORMAT, "version": VERSION, "app_version": app_version,
                "exported_at": time.strftime("%Y-%m-%d %H:%M:%S"), **body}
    _write(path, document)
    return sum(len(part) for part in body.values())


def _write(path: Path, document: dict) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".tmp")
    temporary.write_text(json.dumps(document, ensure_ascii=False, indent=2), "utf-8")
    temporary.replace(path)


# --- Lecture et aperçu d'un fichier --- #
class Refused(Exception):
    """Le fichier ne peut pas être restauré ; le message est en français et tient lieu de réponse."""


def load(path: Path) -> tuple[dict, list[str]]:
    """Lit, migre et nettoie un fichier de sauvegarde. Ne change rien. Lève Refused s'il est inutilisable."""
    try:
        if path.stat().st_size > 1_000_000:
            raise Refused("Ce fichier est trop gros pour être une sauvegarde de réglages.")
        document = json.loads(path.read_text("utf-8-sig"))
    except OSError:
        raise Refused("Ce fichier est introuvable ou illisible.")
    except ValueError:
        raise Refused("Ce fichier est abîmé : ce n'est pas une sauvegarde valide. Rien n'a changé.")
    if not isinstance(document, dict) or document.get("format") != FORMAT:
        raise Refused("Ce fichier n'est pas une sauvegarde de réglages Multi-Claude. Rien n'a changé.")
    version = document.get("version")
    if not isinstance(version, int) or isinstance(version, bool) or version < 1:
        raise Refused("La version de cette sauvegarde est illisible. Rien n'a changé.")
    if version > VERSION:
        raise Refused("Cette sauvegarde vient d'une version plus récente de Multi-Claude. Mets l'application à jour. Rien n'a changé.")
    try:
        while version < VERSION:
            document = MIGRATIONS[version](document)
            version += 1
    except (KeyError, TypeError, ValueError, AttributeError):
        raise Refused("Cette ancienne sauvegarde ne peut pas être convertie. Rien n'a changé.")
    notes: list[str] = []
    for known in document:
        if known not in NAMES and known not in ("format", "version", "app_version", "exported_at"):
            notes.append(f"« {str(known)[:30]} » est inconnu : ignoré.")
    return {section: clean(section, document.get(section), notes) for section in NAMES}, notes


def _who(key: str) -> str:
    app, _, name = key.partition("|")
    return f"{app.capitalize()} {name}".strip() if name else app.capitalize() + (" (principal)" if app != "antigravity" else "")


def describe(section: str, name: str, value) -> str:
    if section == "bar":
        return f"{_who(name)} : {'toujours' if value == 'always' else 'jamais'} dans l'îlot"
    if section == "labels":
        return f"{_who(name)} sera nommé « {value} »"
    return f"{name} : {value}"


def changes(current: dict, wanted: dict) -> list[tuple[str, str, object]]:
    """Ce qui change vraiment : (section, nom, nouvelle valeur). Une valeur déjà en place n'est pas listée."""
    return [(section, name, value) for section in NAMES for name, value in wanted[section].items()
            if current[section].get(name) != value]


def preview(data: Path, registry, path: Path) -> tuple[list[tuple], list[str], str]:
    """(changements, remarques, texte à montrer pour confirmer). Lève Refused."""
    wanted, notes = load(path)
    todo = changes(collect(data, registry), wanted)
    if not todo:
        raise Refused("Ces réglages sont déjà ceux d'aujourd'hui : rien à restaurer." + (" " + " ".join(notes) if notes else ""))
    lines = [f"Restaurer {len(todo)} réglage{'s' if len(todo) > 1 else ''} ?"]
    for section in NAMES:
        mine = [item for item in todo if item[0] == section]
        if mine:
            lines.append(f"• {NAMES[section].capitalize()} : " + "; ".join(describe(*item) for item in mine[:3])
                         + (f" et {len(mine) - 3} autre{'s' if len(mine) > 4 else ''}" if len(mine) > 3 else ""))
    if notes:
        lines.append(f"{len(notes)} élément{'s' if len(notes) > 1 else ''} ignoré{'s' if len(notes) > 1 else ''} (inconnu ou invalide).")
    lines.append("Les réglages actuels sont gardés dans data/sauvegardes pour revenir en arrière.")
    return todo, notes, "\n".join(lines)


# --- Application --- #
def snapshot(data: Path, registry, app_version: str) -> Path:
    """Garde les réglages actuels avant une restauration ; ne conserve que les KEPT dernières."""
    folder = data / "sauvegardes"
    target = folder / time.strftime("avant-restauration-%Y%m%d-%H%M%S.json")
    export(data, registry, app_version, target)
    for old in sorted(folder.glob("avant-restauration-*.json"))[:-KEPT]:
        try:
            old.unlink()
        except OSError:
            pass
    return target


def latest(data: Path) -> Path | None:
    found = sorted((data / "sauvegardes").glob("avant-restauration-*.json"))
    return found[-1] if found else None


def apply(data: Path, registry, todo: list[tuple], write_file) -> None:
    """Applique les changements. `write_file(path, bytes)` écrit un fichier sans l'abîmer en cas de coupure.
    Si une étape échoue, ce qui avait été écrit est remis comme avant et l'erreur est relevée."""
    before = collect(data, registry)
    raw = {name: (data / name).read_bytes() if (data / name).exists() else None for name in FILES}
    try:
        _apply(data, registry, todo, write_file, before)
    except Exception:
        _undo(data, registry, before, raw, write_file)
        raise


def _apply(data: Path, registry, todo, write_file, before: dict) -> None:
    pick = lambda section: {name: value for s, name, value in todo if s == section}
    values, bar = pick("registry"), pick("bar")
    if values or bar:
        registry.write(values, bar, [])
    for section, file in (("labels", "labels.json"), ("options", "options.json")):
        change = pick(section)
        if change:
            kept = _json(data / file)
            merged = {**(kept if isinstance(kept, dict) else {}), **change}
            write_file(data / file, json.dumps(merged, ensure_ascii=False, indent=2).encode("utf-8"))
    change = pick("alerts")
    if change:
        kept = _json(data / "alerts.json")
        kept = kept if isinstance(kept, dict) else {}
        settings = kept.get("settings") if isinstance(kept.get("settings"), dict) else {}
        kept["settings"] = {**settings, **change}
        write_file(data / "alerts.json", json.dumps(kept, ensure_ascii=False, indent=2).encode("utf-8"))


def _undo(data: Path, registry, before: dict, raw: dict, write_file) -> None:
    for name, content in raw.items():
        try:
            if content is None:
                (data / name).unlink()
            else:
                write_file(data / name, content)
        except OSError:
            pass
    now, bar = registry.read()
    gone = [name for name in now if name in REGISTRY and name not in before["registry"]]
    gone += ["Bar|" + name for name in bar if name not in before["bar"]]
    try:
        registry.write(before["registry"], before["bar"], gone)
    except OSError:
        pass
