"""Après une mise à jour de Claude ou Codex : retrouver les comptes qui étaient ouverts.

Une mise à jour MSIX ferme les fenêtres et change le dossier d'installation (la version est dans son nom).
Un compte disparu n'est proposé à la réouverture que si l'exécutable installé a changé juste après :
une fermeture volontaire ou un plantage ne déclenche rien. Chaque changement n'est proposé qu'une fois,
donc pas de boucle. Rien ne s'ouvre sans l'accord de l'utilisateur.
"""
from __future__ import annotations

from typing import Optional

WINDOW_SECONDS = 600  # un compte disparu compte pour une mise à jour pendant ce délai

Name = Optional[str]  # nom du profil, ou None pour l'instance principale


class Relaunch:
    def __init__(self) -> None:
        self.installed: dict[str, str] = {}  # application -> exécutable installé
        self.open: dict[str, set[Name]] = {}  # application -> comptes ouverts au dernier relevé
        self.lost: dict[str, dict[Name, float]] = {}  # application -> comptes disparus et quand

    def seen(self, app: str, names: set[Name], now: float) -> None:
        """Le relevé des comptes ouverts : note ceux qui viennent de disparaître, oublie ceux qui sont revenus."""
        lost = self.lost.setdefault(app, {})
        for name in self.open.get(app, set()) - names:
            lost[name] = now
        for name in list(lost):
            if name in names or now - lost[name] > WINDOW_SECONDS:
                del lost[name]
        self.open[app] = set(names)

    def pending(self, app: str) -> bool:
        return bool(self.lost.get(app))

    def changed(self, app: str, exe: str | None, now: float) -> list[Name]:
        """L'exécutable installé maintenant. Rend les comptes à proposer si une mise à jour vient d'avoir lieu."""
        if not exe:
            return []  # l'installation est en cours : le dossier n'existe pas encore
        before = self.installed.get(app)
        self.installed[app] = exe
        if before is None or before == exe:
            return []
        lost = self.lost.get(app, {})
        names = [name for name, when in lost.items() if now - when <= WINDOW_SECONDS]
        lost.clear()
        return sorted(names, key=lambda name: (name is not None, name or ""))
