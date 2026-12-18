"""L'historique des quotas, et le temps qu'il reste au rythme actuel.

Chaque relevé est ajouté à data/quota-history.jsonl, une ligne par limite :
{"t": quand, "k": "claude|Perso", "g": "Gemini" ou "", "l": "5h", "left": 72, "r": remise à zéro ou 0}
Seuls les pourcentages restants et les dates sont gardés, jamais de jeton ni de contenu. Le fichier reste
sur ce PC, 30 jours au plus, et l'utilisateur peut l'effacer.
"""
from __future__ import annotations

import json
import time
from pathlib import Path

KEEP = 30 * 24 * 3600   # durée de conservation
STILL = 30 * 60         # un relevé inchangé n'est noté qu'une fois par demi-heure : la courbe reste continue
SAME_CYCLE = 120        # la date de remise à zéro varie de quelques secondes d'un relevé à l'autre
RECENT = 3 * 3600       # mémoire gardée pour l'estimation

# Estimation : rythme mesuré sur les 2 dernières heures et sur les 45 dernières minutes du même cycle.
LONG, SHORT = 2 * 3600, 45 * 60
FRESH = 15 * 60         # dernier relevé plus vieux : on ne sait plus ce qui se passe
SPAN = 20 * 60          # durée mesurée minimale
DROP = 3                # baisse minimale, en points : en dessous, l'arrondi du service domine


def series(sample: dict) -> tuple:
    return sample["k"], sample.get("g", ""), sample["l"]


def _at(samples: list[dict], when: float) -> dict | None:
    """Le dernier relevé fait au plus tard à `when`."""
    found = None
    for sample in samples:
        if sample["t"] > when:
            break
        found = sample
    return found


def estimate(samples: list[dict], now: float) -> dict | None:
    """Quand la limite sera épuisée si le rythme récent continue. None quand on ne peut pas le dire honnêtement :
    relevés trop vieux ou trop rares, baisse trop faible, pause en cours.

    Renvoie {"rate": points par heure, "empty_at", "early", "late": dates, "lasts": vrai si la remise à zéro
    arrive avant, "since": date du dernier relevé}.
    """
    if not samples:
        return None
    last = samples[-1]
    if now - last["t"] > FRESH or last["left"] <= 0:
        return None
    cycle = [s for s in samples if abs(s.get("r", 0) - last.get("r", 0)) <= SAME_CYCLE and s["t"] >= last["t"] - LONG]
    first = cycle[0]
    if last["t"] - first["t"] < SPAN or first["left"] - last["left"] < DROP:
        return None
    before = _at(cycle, last["t"] - SHORT)
    if before is not None and before["left"] <= last["left"]:
        return None  # rien consommé depuis 45 minutes : une pause, pas un rythme
    rates = [(first["left"] - last["left"]) / (last["t"] - first["t"])]
    if before is not None and last["t"] - before["t"] >= SPAN:
        rates.append((before["left"] - last["left"]) / (last["t"] - before["t"]))
    empty = [last["t"] + last["left"] / rate for rate in rates]
    reset = last.get("r", 0)
    return {"rate": round(rates[0] * 3600, 1), "empty_at": round(empty[0]), "early": round(min(empty)),
            "late": round(max(empty)), "lasts": bool(reset) and min(empty) >= reset, "since": round(last["t"])}


class History:
    def __init__(self, path: Path) -> None:
        self.path = path
        self.recent: dict[tuple, list[dict]] = {}
        self.read_at: dict[tuple, float] = {}  # dernier relevé vu, même s'il n'a pas été noté
        self.load(time.time())

    def load(self, now: float) -> None:
        """Lit le fichier, en retirant ce qui a plus de 30 jours."""
        kept, lines = [], []
        try:
            text = self.path.read_text("utf-8")
        except OSError:
            return
        for line in text.splitlines():
            try:
                sample = json.loads(line)
                if not isinstance(sample, dict) or not isinstance(sample.get("left"), (int, float)):
                    continue
                if now - float(sample["t"]) <= KEEP:
                    kept.append(sample)
                    lines.append(line)
            except (ValueError, KeyError, TypeError):
                continue  # ligne coupée par un arrêt brutal
        if len(lines) != len(text.splitlines()):
            try:
                self.path.write_text("".join(line + "\n" for line in lines), "utf-8")
            except OSError:
                pass
        for sample in kept:
            if now - sample["t"] <= RECENT:
                self.recent.setdefault(series(sample), []).append(sample)

    def record(self, key: str, limits: list[dict], checked_at: float) -> None:
        """Un relevé : {group, label, left, resets} par limite. Le même relevé reçu deux fois n'est noté qu'une fois."""
        lines = []
        for limit in limits:
            sample = {"t": round(checked_at), "k": key, "g": limit.get("group", ""), "l": limit["label"],
                      "left": limit["left"], "r": round(limit.get("resets") or 0)}
            name = series(sample)
            if checked_at <= self.read_at.get(name, 0):
                continue
            self.read_at[name] = checked_at
            known = self.recent.setdefault(name, [])
            last = known[-1] if known else None
            if (last is not None and last["left"] == sample["left"] and abs(last["r"] - sample["r"]) <= SAME_CYCLE
                    and sample["t"] - last["t"] < STILL):
                continue
            known.append(sample)
            while known and sample["t"] - known[0]["t"] > RECENT:
                known.pop(0)
            lines.append(json.dumps(sample, ensure_ascii=False))
        if not lines:
            return
        try:
            self.path.parent.mkdir(parents=True, exist_ok=True)
            with self.path.open("a", encoding="utf-8") as file:
                file.write("".join(line + "\n" for line in lines))
        except OSError:
            pass  # l'historique est un plus : un disque plein ne doit rien bloquer

    def pace(self, key: str, group: str, label: str, now: float) -> dict | None:
        samples = self.recent.get((key, group, label), [])
        last_read = self.read_at.get((key, group, label))
        if samples and last_read and last_read > samples[-1]["t"]:
            # Relevé inchangé non noté : il compte comme le plus récent.
            samples = samples + [{**samples[-1], "t": last_read}]
        return estimate(samples, now)

    def clear(self) -> None:
        self.recent.clear()
        self.read_at.clear()
        try:
            self.path.unlink()
        except FileNotFoundError:
            pass
