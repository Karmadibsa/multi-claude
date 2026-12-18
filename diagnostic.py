"""Diagnostic local : ce que Multi-Claude sait de lui-même, expurgé avant d'être montré ou enregistré.

Rien n'est envoyé : le rapport est affiché, puis enregistré par l'utilisateur s'il le veut.
Expurgation : noms de comptes, adresses e-mail, dossier personnel, jetons, cookies et identifiants de session.
"""
from __future__ import annotations

import json
import platform
import re
import sys
import time
from pathlib import Path

MAX_TEXT = 400  # un message d'erreur plus long est coupé : le début suffit à comprendre

# Jetons connus, par ordre de précision.
_SECRETS = [
    re.compile(r"\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{4,}\.[A-Za-z0-9_\-]*"),            # JWT
    re.compile(r"\b(?:sk|pk|rk)-[A-Za-z0-9_\-]{8,}"),                                         # clés d'API
    re.compile(r"\bgh[pousr]_[A-Za-z0-9]{16,}"),                                              # jetons GitHub
    re.compile(r"\bxox[abprs]-[A-Za-z0-9\-]{8,}"),
    re.compile(r"\bAKIA[0-9A-Z]{12,}"),
]
_BEARER = re.compile(r"(?i)\b(Bearer|Basic)\s+[A-Za-z0-9._~+/=\-]{6,}")
_HEADER = re.compile(r"(?im)^(\s*(?:set-)?cookie\s*:).*$")
_PAIR = re.compile(
    r"""(?ix)
    (?P<key>["']?[\w\-.]*(?:token|secret|cookie|session|sessionkey|sessionid|password|passwd|pwd|authorization|api[_\-]?key|apikey|auth)[\w\-.]*["']?)
    (?P<sep>\s*[:=]\s*)
    (?P<val>"[^"\n]*"|'[^'\n]*'|[^\s,;&"'}\]]+)""")
_UUID = re.compile(r"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b")
_LONG = re.compile(r"(?<![\w/\\.\-])(?=[A-Za-z0-9_\-]*\d)(?=[A-Za-z0-9_\-]*[A-Za-z])[A-Za-z0-9_\-]{32,}(?![\w/\\.\-])")
_MAIL = re.compile(r"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+")
_USER_PATH = re.compile(r"(?i)(?:[A-Za-z]:)?[\\/]+(?:Users|home)[\\/]+(?![\\/]*%USERPROFILE%)[^\\/\s\"'<>|:*?]+")
_ESCAPED = re.compile(r"(?i)([A-Za-z]:)?(?:\\\\|/)+(Users|home)(?:\\\\|/)+[^\\/\s\"'<>|:*?]+")


def _hide_value(match: "re.Match[str]") -> str:
    value = match.group("val")
    quote = value[0] if value[:1] in "\"'" else ""
    return f"{match.group('key')}{match.group('sep')}{quote}[secret masqué]{quote}"


def redact(text: str, names: list[str] | tuple[str, ...] = (), home: str = "") -> str:
    """Le texte sans secret, sans e-mail, sans dossier personnel ni nom de compte.

    `names` : les noms de comptes, remplacés par « Compte 1 », « Compte 2 »… dans l'ordre donné.
    `home` : le dossier personnel de l'utilisateur, remplacé par %USERPROFILE%.
    """
    if not isinstance(text, str):
        text = str(text)
    text = _HEADER.sub(lambda m: m.group(1) + " [secret masqué]", text)
    text = _BEARER.sub(lambda m: m.group(1) + " [secret masqué]", text)
    for pattern in _SECRETS:
        text = pattern.sub("[secret masqué]", text)
    text = _PAIR.sub(_hide_value, text)
    text = _UUID.sub("[identifiant masqué]", text)
    text = _LONG.sub("[secret masqué]", text)
    text = _MAIL.sub("[e-mail masqué]", text)
    # Dossier personnel : le vrai d'abord (dans toutes ses écritures), puis tout C:\Users\<quelqu'un>.
    for one in sorted({home, home.replace("\\", "/"), home.replace("\\", "\\\\")} - {""}, key=len, reverse=True):
        text = re.sub(re.escape(one), "%USERPROFILE%", text, flags=re.IGNORECASE)
    text = _ESCAPED.sub("%USERPROFILE%", text)
    text = _USER_PATH.sub("%USERPROFILE%", text)
    user = Path(home).name if home else ""
    ranked = [(n, f"Compte {rank}") for rank, n in enumerate(names, 1) if n and n.strip()]
    if len(user) > 2:
        ranked.append((user, "[utilisateur]"))
    for name, alias in sorted(ranked, key=lambda pair: len(pair[0]), reverse=True):
        text = re.sub(r"(?<![\w])" + re.escape(name.strip()) + r"(?![\w])", alias, text, flags=re.IGNORECASE)
    return text


def redact_data(data, names=(), home: str = ""):
    """Même chose sur un JSON entier (textes, listes, dictionnaires), clés comprises."""
    if isinstance(data, str):
        return redact(data, names, home)
    if isinstance(data, list):
        return [redact_data(item, names, home) for item in data]
    if isinstance(data, dict):
        return {redact(str(key), names, home): redact_data(value, names, home) for key, value in data.items()}
    return data


# --- Causes et conseils : réseau, application absente, connexion, incompatibilité, moteur --- #
def cause(error: str, installed: bool = True) -> tuple[str, str]:
    """(cause, conseil) d'une erreur de lecture des quotas. Vide si tout va bien."""
    low = (error or "").lower()
    if not installed:
        return "application absente", "Installe l'application, ou ouvre-la une fois pour qu'elle apparaisse."
    if not low:
        return "", ""
    if "network" in low or "réseau" in low or "could not reach" in low or "timed out" in low:
        return "réseau", "Vérifie la connexion internet puis actualise. Le relevé reprend tout seul."
    if "too many" in low or "trop de requêtes" in low:
        return "limite de requêtes", "Attends quelques minutes : le prochain relevé se fera sans toi."
    if any(word in low for word in ("not signed in", "non connecté", "expired", "expirée", "denied", "refusé", "login")):
        return "connexion", "Reconnecte ce compte depuis Réglages > Comptes."
    if any(word in low for word in ("locked", "verrouillée", "unreadable", "illisible")):
        return "session verrouillée ou illisible", "Ferme la fenêtre de ce compte puis actualise."
    if "ouvre antigravity" in low:
        return "application fermée", "Ouvre Antigravity : ses quotas ne se lisent que lorsqu'il tourne."
    if any(word in low for word in ("unexpected", "format", "json", "schema", "incompat", "version")):
        return "incompatibilité", "L'application a peut-être changé de format : vérifie les mises à jour de Multi-Claude."
    return "autre", "Actualise ; si cela persiste, exporte ce rapport et joins-le à un signalement."


def size_of(folder: Path, limit: int = 40) -> list[dict]:
    """Taille de chaque fichier du dossier de données (jamais leur contenu)."""
    files = []
    try:
        for entry in sorted(folder.iterdir(), key=lambda p: p.name.lower()):
            if entry.is_file() and len(files) < limit:
                files.append({"fichier": entry.name, "octets": entry.stat().st_size})
    except OSError:
        pass
    return files


def clock(epoch: float | None) -> str:
    return "" if not epoch else time.strftime("%Y-%m-%d %H:%M:%S", time.localtime(epoch))


def system_facts() -> dict:
    return {"windows": platform.platform(), "python": sys.version.split()[0]}


def build(facts: dict, names: list[str], home: str, now: float | None = None) -> dict:
    """Le rapport expurgé. `facts` vient du moteur (versions, applications, comptes, fichiers).

    Les noms de comptes y sont déjà remplacés par « Compte N » ; `redact_data` est une seconde barrière
    pour tout ce qui vient d'ailleurs (messages d'erreur, noms de fichiers).
    """
    report = {"rapport": "Diagnostic Multi-Claude", "genere": clock(now or time.time()), **facts}
    return redact_data(report, names, home)


def render(report: dict) -> str:
    return json.dumps(report, ensure_ascii=False, indent=2)


def summary(report: dict) -> list[str]:
    """Quelques lignes lisibles pour la page Réglages : ce qui sera exporté, en plus court."""
    lines = [f"Multi-Claude {report.get('multi_claude', '?')}, Windows {report.get('windows', '?')}, Python {report.get('python', '?')}"]
    for app in report.get("applications", []):
        state = "absente" if not app.get("installee") else "ouverte" if app.get("ouverte") else "installée"
        version = f" {app['version']}" if app.get("version") else ""
        lines.append(f"{app.get('nom', '?')}{version} : {state}, {app.get('comptes', 0)} compte(s)")
    for account in report.get("comptes", []):
        read = account.get("dernier_releve") or "jamais lu"
        problem = f" — {account['cause']} : {account['erreur']}" if account.get("erreur") else ""
        lines.append(f"{account.get('nom', '?')} ({account.get('application', '?')}) : relevé {read}{problem}")
    engine_state = report.get("moteur", {})
    lines.append("Moteur : " + engine_state.get("etat", "inconnu"))
    total = sum(item.get("octets", 0) for item in report.get("fichiers", []))
    lines.append(f"Données : {len(report.get('fichiers', []))} fichier(s), {total / 1024:.1f} Ko")
    return lines
