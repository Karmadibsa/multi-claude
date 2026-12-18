"""Décide quand prévenir : quota presque épuisé ou revenu, session qui attend, travail terminé, connexion expirée.

Ce module ne lit rien des comptes et n'affiche rien. backend.py lui donne ce qu'il observe, MultiClaude.exe
montre le résultat. Réglages et derniers quotas signalés sont gardés dans data/alerts.json : un redémarrage
ne répète pas une alerte.
"""
from __future__ import annotations

import json
import time
from pathlib import Path

KINDS = ("low", "back", "waiting", "done", "login")
LEVELS = (25, 10, 5)
NIGHT = (22, 8)        # silence de nuit, en heures
FRESH = 10 * 60        # un relevé plus vieux ne dit rien de l'instant présent
STEADY = 4             # un changement d'activité doit tenir ce temps : l'état d'une session peut clignoter
LONG_WORK = 30         # un travail plus court se termine sous les yeux de l'utilisateur
PAUSE = 60             # délai entre deux alertes d'activité du même genre, pour un compte
RENEWED = 30 * 60      # une remise à zéro repousse l'échéance ; en dessous, c'est un arrondi du service
KEPT = 120             # durée pendant laquelle une alerte reste proposée à l'interface


def name_of(key: tuple) -> str:
    return f"{key[0]}|{key[1] or ''}"


def window(label: str) -> str:
    """« 5h » se lit « 5 h »."""
    return f"{label[:-1]} {label[-1]}" if label[:-1].isdigit() else label


def number(value) -> bool:
    return isinstance(value, (int, float)) and not isinstance(value, bool)


def valid_setting(name: str, value) -> bool:
    """Un réglage connu, avec une valeur du bon genre."""
    if name in (*KINDS, "windows", "night"):
        return isinstance(value, bool)
    if name == "quiet_until":
        return number(value)
    if name == "levels":
        return isinstance(value, list) and all(level in LEVELS for level in value)
    if name == "muted":
        return isinstance(value, list) and all(isinstance(key, str) for key in value)
    return False


class Alerts:
    def __init__(self, path: Path, write) -> None:
        self.path, self.write = path, write
        self.settings = {**{kind: True for kind in KINDS}, "levels": list(LEVELS), "windows": False,
                         "night": False, "quiet_until": 0, "muted": []}
        self.seen: dict[str, dict] = {}     # limite -> plus bas niveau vu et échéance, depuis sa remise à zéro
        self.read_at: dict[str, float] = {}
        self.logged: dict[str, bool] = {}
        self.activity: dict[str, dict] = {}
        self.last: dict[tuple[str, str], float] = {}
        self.events: list[dict] = []
        self.count = 0
        self.load()

    # --- Réglages --- #
    def load(self) -> None:
        try:
            saved = json.loads(self.path.read_text("utf-8"))
        except (OSError, ValueError):
            return
        if not isinstance(saved, dict):
            return
        if isinstance(saved.get("settings"), dict):
            for name, value in saved["settings"].items():
                self.accept(name, value)
        if isinstance(saved.get("seen"), dict):
            self.seen = {limit: {"low": entry["low"], "resets": entry["resets"]} for limit, entry in saved["seen"].items()
                         if isinstance(entry, dict) and number(entry.get("low")) and number(entry.get("resets"))}

    def save(self) -> None:
        try:
            self.path.parent.mkdir(parents=True, exist_ok=True)
            self.write(self.path, json.dumps({"settings": self.settings, "seen": self.seen},
                                             ensure_ascii=False, indent=2).encode("utf-8"))
        except OSError:
            pass  # les alertes continuent ; au pire, l'une d'elles se répétera après un redémarrage

    def accept(self, name: str, value) -> bool:
        valid = valid_setting(name, value)
        if valid:
            self.settings[name] = value
        return valid

    def change(self, order: dict, now: float) -> None:
        """Un réglage modifié dans le menu."""
        name, value = order.get("set"), order.get("value")
        if name == "level" and order.get("level") in LEVELS:
            levels = set(self.settings["levels"]) - {order["level"]} | ({order["level"]} if value else set())
            changed = self.accept("levels", sorted(levels, reverse=True))
        elif name == "account" and isinstance(order.get("account"), str):
            muted = set(self.settings["muted"]) - {order["account"]} | (set() if value else {order["account"]})
            changed = self.accept("muted", sorted(muted))
        elif name == "quiet":
            changed = self.accept("quiet_until", now + 3600 if value else 0)
        else:
            changed = name in (*KINDS, "windows", "night") and self.accept(name, value)
        if changed:
            self.save()

    def quiet(self, now: float) -> bool:
        hour = time.localtime(now).tm_hour
        return now < self.settings["quiet_until"] or (self.settings["night"] and (hour >= NIGHT[0] or hour < NIGHT[1]))

    # --- Observations --- #
    def quotas(self, key: tuple, label: str, limits: list[dict], checked_at: float, now: float) -> None:
        """limits : group, label, left et resets (secondes depuis 1970, ou 0) de chaque limite principale."""
        account = name_of(key)
        if now - checked_at > FRESH or checked_at <= self.read_at.get(account, 0):
            return  # relevé ancien, ou déjà traité
        self.read_at[account] = checked_at
        before, low, back = dict(self.seen), [], []
        for limit in limits:
            left, resets = limit["left"], limit["resets"]
            place = f"{account}|{limit['group']}|{limit['label']}"
            known = self.seen.get(place)
            if known is None:
                self.seen[place] = {"low": left, "resets": resets}
                continue
            renewed = known["resets"] and (checked_at >= known["resets"] or resets > known["resets"] + RENEWED)
            if renewed and left > known["low"]:
                if known["low"] <= max(self.settings["levels"], default=0):
                    back.append(limit)
                self.seen[place] = {"low": left, "resets": resets}
                continue
            crossed = [level for level in (*self.settings["levels"], 0) if left <= level < known["low"]]
            if crossed:
                low.append({**limit, "level": min(crossed)})
            self.seen[place] = {"low": min(left, known["low"]), "resets": resets or known["resets"]}
        for kind, changed in (("low", low), ("back", back)):
            for limit in changed:
                # Une autre limite à zéro bloque déjà ce quota : celle-ci ne change rien pour l'instant.
                if any(other["label"] != limit["label"] and other["group"] == limit["group"] and other["left"] <= 0 for other in limits):
                    continue
                # Ce qui permet à l'interface d'effacer l'alerte quand elle n'est plus vraie.
                extra = {"group": limit["group"], "label": limit["label"], "left": limit["left"], "level": limit.get("level", 0)}
                self.add(kind, key, self.quota_text(kind, label, limit, checked_at), now, extra=extra)
        if self.seen != before:
            self.save()

    @staticmethod
    def quota_text(kind: str, label: str, limit: dict, at: float) -> str:
        what = " ".join(filter(None, (limit["group"], window(limit["label"]))))
        if kind == "back":
            return f"{label} : quota {what} revenu, {limit['left']} % restants"
        when = ""
        if limit["resets"] > at:
            form = " à %H:%M" if limit["resets"] - at < 20 * 3600 else " le %d/%m à %H:%M"
            when = time.strftime(form, time.localtime(limit["resets"]))
        if limit["left"] <= 0:
            return f"{label} : quota {what} épuisé" + (f", retour{when}" if when else "")
        return f"{label} : {limit['left']} % restants sur {what}" + (f", remise à zéro{when}" if when else "")

    def login(self, key: tuple, label: str, signed_out: bool, now: float) -> None:
        account = name_of(key)
        if signed_out and self.logged.get(account):
            self.add("login", key, f"{label} : connexion expirée, reconnecte ce compte", now)
        self.logged[account] = not signed_out

    def sessions(self, key: tuple, label: str, counts: dict | None, now: float) -> None:
        """counts : sessions busy, waiting et idle du compte, ou None si sa fenêtre est fermée."""
        account = name_of(key)
        if counts is None:
            self.activity.pop(account, None)
            return
        current = (counts["busy"], counts["waiting"], counts["idle"])
        state = self.activity.get(account)
        if state is None:
            self.activity[account] = {"settled": current, "seen": current, "since": now, "busy_since": now}
            return
        if current != state["seen"]:
            state["seen"], state["since"] = current, now
        if current == state["settled"] or now - state["since"] < STEADY:
            return
        old, state["settled"] = state["settled"], current
        if current[1] > old[1]:
            self.add("waiting", key, f"{label} attend ta réponse", now, PAUSE)
        # Une session fermée en plein travail disparaît sans devenir inactive : rien n'est terminé.
        elif current[0] < old[0] and current[2] > old[2] and state["since"] - state["busy_since"] >= LONG_WORK:
            self.add("done", key, f"{label} a terminé", now, PAUSE)
        if current[0] and not old[0] and not old[1]:
            state["busy_since"] = state["since"]  # reprendre après une réponse prolonge le même travail

    # --- Sortie --- #
    def add(self, kind: str, key: tuple, text: str, now: float, pause: float = 0, extra: dict | None = None) -> None:
        account = name_of(key)
        if not self.settings[kind] or account in self.settings["muted"] or self.quiet(now):
            return
        if pause and now - self.last.get((kind, account), float("-inf")) < pause:
            return
        self.last[kind, account] = now
        self.push(kind, key, text, now, extra)

    def push(self, kind: str, key: tuple, text: str, now: float, extra: dict | None = None) -> None:
        self.count += 1
        self.events.append({**(extra or {}), "id": self.count, "kind": kind, "app": key[0], "name": key[1], "text": text, "at": now})

    def state(self, now: float) -> dict:
        self.events = [event for event in self.events if now - event["at"] < KEPT]
        return {**{name: value for name, value in self.settings.items() if name != "quiet_until"},
                "quiet": now < self.settings["quiet_until"],
                "events": [{name: value for name, value in event.items() if name != "at"} for event in self.events]}
