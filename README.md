<h1 align="center">Multi-Claude</h1>

<p align="center">
  Les quotas de tous tes comptes Claude, Codex et Antigravity, toujours visibles en haut de l'écran.<br>
  <em>A small Windows island showing the live quotas of all your Claude, Codex and Antigravity accounts.</em>
</p>

<p align="center"><img src="docs/ilot.png" alt="L'îlot au repos, puis agrandi en noir, en blanc et en verre" width="900"></p>

<p align="center"><sub>Comptes et quotas fictifs.</sub></p>

> Basé sur [**AI Multi-Instance**](https://github.com/Zoltak-Dev/ai-multi-instance) de Zoltak-Dev, sous licence MIT.
> Le gestionnaire de comptes, la lecture des quotas Claude et Codex et le relais automatique de Codex viennent de ce projet.
> Multi-Claude y ajoute l'îlot, ses menus et Antigravity.

## Ce que montre l'îlot

- **Au repos :** l'icône de chaque application ouverte et deux petites barres. Celle du haut est la limite de 5 h, celle du bas la limite de 7 jours.
- **Agrandi, depuis le menu :** les pourcentages restants et le délai avant chaque remise à zéro.
- **Vague animée :** l'IA travaille en ce moment (Claude Code et Codex).
- **Antigravity :** Gemini et Claude sont affichés séparément, car leurs quotas sont indépendants.

## Installation

Il faut Windows 10 ou 11, [Python](https://www.python.org/downloads/windows/) 3.9 ou plus récent, et au moins une des applications Claude, Codex ou Antigravity.

1. Télécharge le projet avec **Code → Download ZIP** et décompresse-le, ou clone-le :

   ```powershell
   git clone https://github.com/Karmadibsa/multi-claude.git
   ```

2. Double-clique sur `build.bat`. Il crée `MultiClaude.exe` en quelques secondes, avec le compilateur déjà présent dans Windows.
3. Lance `MultiClaude.exe`. Garde-le dans son dossier : il a besoin des autres fichiers.

## Utilisation

| Geste | Effet |
| --- | --- |
| Clic sur un compte | Passe à sa fenêtre, l'îlot reste compact |
| Clic droit sur l'îlot | Menu, avec en haut : Actualiser, Centrer, Agrandir |
| Clic droit sur un compte | En plus : fermer, renommer, se reconnecter, choisir quand il apparaît dans l'îlot |
| Bouton rond à droite, îlot agrandi | Le menu : ouvrir un compte fermé, en ajouter un, actualiser, changer de style, régler, quitter |
| Glisser l'îlot | Le déplace le long du bord de l'écran |

Les réglages permettent aussi d'agrandir l'îlot au clic, au survol ou toujours, de lui réserver une place en haut de l'écran et de le lancer au démarrage de Windows.

### Styles

Noir, blanc, ou verre : neutre, bleu, violet, rose ou vert. Le menu **Effet de verre** va de *Léger* à *Verre liquide*. Plus il est poussé, plus les couleurs passent à travers et plus les bords courbent l'image. Le fond reste toujours fortement flouté pour que les chiffres se lisent. *Verre liquide* courbe fortement les bords, comme une goutte, mais se lit moins bien devant une page blanche.

Avec un style verre, l'îlot n'apparaît pas dans les captures ni les partages d'écran. Windows doit l'en exclure pour qu'il ne se reflète pas dans son propre verre.

### Animations

Le menu **Animations** règle leur style (*Aucune*, *Douces*, *Élastiques* ou *Gélatine*) et leur vitesse. Si les effets d'animation sont coupés dans Windows, l'îlot les coupe aussi.

Les réglages s'appliquent tout de suite et le menu reste ouvert, pour comparer facilement.

### Gestionnaire complet

Le menu en console d'AI Multi-Instance reste disponible avec `python main.py`, par exemple pour supprimer un compte ou utiliser le relais automatique de Codex. Son mode d'emploi est dans le [README d'origine](https://github.com/Zoltak-Dev/ai-multi-instance#readme).

## Tes données

Il n'y a ni serveur Multi-Claude, ni statistiques d'utilisation.

- **Claude et Codex :** la session enregistrée sur ton PC sert à demander tes quotas à `claude.ai` et `chatgpt.com`, toutes les 5 minutes.
- **Antigravity :** le quota est demandé à l'application elle-même, sur ton PC, avec le jeton local qu'elle dépose dans ton dossier utilisateur.
- **État « travaille » :** seuls les états des sessions sont relevés, pas le contenu des conversations.
- **Style verre :** la bande d'écran derrière l'îlot est lue pour être floutée. L'image reste en mémoire.
- **Mises à jour :** le gestionnaire en console consulte GitHub au démarrage.

Les dossiers `ClaudeProfiles/`, `CodexProfiles/` et `data/` contiennent tes connexions. Ne les partage jamais. Git les ignore.

## Limites

- Les quotas viennent d'accès non documentés : une mise à jour d'une application peut casser leur lecture.
- L'îlot s'affiche sur l'écran principal seulement.
- L'interface est en français.
- Vérifie que les conditions de chaque service t'autorisent à utiliser plusieurs comptes.

## Développement

| Fichier | Rôle |
| --- | --- |
| `app/` | L'interface (C#, WPF) : îlot, menus, styles |
| `backend.py` | Relie l'interface aux applications |
| `activity.py` | Activité des sessions et quotas d'Antigravity |
| `engine.py`, `usage.py`, `main.py`, `afk.py` | AI Multi-Instance |

```powershell
python -m unittest discover
```

Ces tests couvrent le gestionnaire d'origine, pas l'îlot.

## Licence

[MIT](LICENSE). Projet indépendant, sans lien avec Anthropic, OpenAI ou Google. Les noms et les icônes appartiennent à leurs propriétaires ; les icônes sont lues dans les applications installées, aucune n'est distribuée ici en fichier séparé.
