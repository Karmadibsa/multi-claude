# Contribuer

```powershell
python -m unittest discover
```

`build.bat` compile `MultiClaude.exe`. La CI lance les tests sous Python 3.9 et 3.12 et compile l'exe à chaque push et pull request.

## Mouvement

Le mouvement montre ce qui a changé et d'où cela vient. Il n'est jamais décoratif. Toute nouvelle interface passe par ce système.

**Réglages communs**, dans la classe `Motion` (`app/MultiClaude.cs`) :

| Nom | Usage |
| --- | --- |
| `Quick`, 120 ms | Survol, disparition |
| `Base`, 220 ms | Apparition, changement d'état |
| `Slow`, 420 ms | Déplacement, fondu de page |
| `Long` | Ressort, selon le réglage de l'utilisateur |
| `Stagger`, 30 ms | Décalage entre deux blocs, sept au plus |
| `Out`, `Soft` | Courbes d'arrivée et de départ |
| `Bounce`, `Stretch` | Ressort franc, ressort retenu |

Dans `theme.xaml`, une durée s'écrit par son nom (`Duration="Quick"`) : elle suit la vitesse choisie et tombe à zéro quand les animations sont coupées.

**Primitives**, dans `app/Flow.cs` :

| Primitive | Quand |
| --- | --- |
| `Flow.Enter`, `Flow.Cascade` | Un bloc ou une rubrique arrive |
| `Flow.Dissolve` | Un contenu en remplace un autre |
| `Flow.Open` | Une ligne s'ajoute à une liste |
| `Flow.Unroll` | Un menu s'ouvre |
| `Flow.Settle`, `Flow.Paint` | Interrupteur, case, couleur de texte |
| `Glider` | Une sélection passe d'un choix à l'autre |
| `Chip.Arrive`, `Leave`, `Stay` | Un compte entre dans l'îlot, en sort, ou se ravise |

**Règles**

- Utiliser `Motion.Run` sans valeur de départ : l'animation repart de ce qui est affiché, donc elle s'interrompt et s'inverse.
- L'action s'exécute tout de suite. Elle n'attend jamais la fin d'une animation.
- Rien ne bouge au premier affichage d'un contrôle : il est déjà dans son état.
- Animer la position et l'opacité. Réserver la largeur et la hauteur aux petits éléments.
- Pas de rebond sur une dimension qui peut approcher zéro.
- Avec `Motion.Reduced`, l'état final s'affiche directement.

**Avant de livrer**, essayer chaque écran : clics rapides et répétés, retour en arrière en pleine animation, style clair et sombre, animations sur *Aucune* et sur *Gélatine*.

## Publier une version

La version de Multi-Claude est `MANAGER_VERSION` dans `engine.py`. Le tag, le nom du ZIP et la version proposée aux utilisateurs en découlent.

1. Dans un même commit sur `main` :
   - augmente `MANAGER_VERSION` (`X.Y.Z`), et les trois numéros de `app/Version.cs` ;
   - dans `CHANGELOG.md`, renomme « Multi-Claude, prochaine version » en `## Multi-Claude vX.Y.Z — Titre` ;
   - mets à jour le nom du ZIP dans la section Installation du README.
2. Pousse `main` et attends que la CI soit verte.
3. Crée et pousse le tag :

   ```powershell
   git tag vX.Y.Z
   ```

   ```powershell
   git push origin vX.Y.Z
   ```

4. La CI vérifie que le tag, `MANAGER_VERSION` et le changelog concordent, construit le ZIP avec `tools/package.py`, puis crée une release **en brouillon** avec `SHA256SUMS.txt`.
5. Relis le brouillon sur GitHub : notes, contenu du ZIP, puis essai du ZIP sur une copie neuve. Publie-le ensuite à la main. Tant qu'il est en brouillon, personne ne se le voit proposer.

Ne renomme pas le ZIP et ne remplace pas les fichiers d'une release publiée. La mise à jour intégrée attend `Multi-Claude-vX.Y.Z.zip`, avec un dossier `Multi-Claude/` à la racine, et vérifie l'empreinte SHA-256 que GitHub calcule pour ce fichier.

Pour vérifier un téléchargement à la main, compare le résultat à `SHA256SUMS.txt` :

```powershell
Get-FileHash .\Multi-Claude-vX.Y.Z.zip -Algorithm SHA256
```

## Revenir en arrière

**Retirer une mauvaise version.** Sur GitHub, repasse la release en brouillon ou coche « pre-release » : elle n'est plus proposée. Corrige, puis publie un numéro **supérieur**. Ne déplace pas et ne réutilise pas un tag publié.

**Sur un PC déjà mis à jour.** Quitte Multi-Claude, puis copie le contenu de `previous-version/` par-dessus le dossier de l'application. Sans ce dossier (mise à jour faite à la main), décompresse l'ancien ZIP par-dessus. Ne supprime jamais `ClaudeProfiles/`, `CodexProfiles/` ni `data/`. La version retirée ne doit plus être publiée, sinon elle sera de nouveau proposée.

## Mises à jour : ce qui est consulté

| Copie | Ce qui est proposé | Installation |
| --- | --- | --- |
| ZIP d'une release | La release stable la plus récente de `Karmadibsa/multi-claude` | Remplace les fichiers du programme |
| Clone Git | Les commits de `main` du fork qui changent le programme | `git merge --ff-only`, sur `main`, sans changement local |

L'îlot vérifie au lancement puis toutes les 6 heures, et ne propose que les releases. Sur un clone Git, il ouvre la page de la release au lieu de l'installer. Le gestionnaire en console (`main.py`) vérifie à son démarrage et suit le tableau ci-dessus.

## Suivre le projet amont

`engine.UPSTREAM_REPO` et `engine.UPSTREAM_VERSION` notent d'où vient le moteur et la dernière version reprise. Ils servent aux développeurs seulement : l'application ne les consulte jamais.

```powershell
git remote add upstream https://github.com/Zoltak-Dev/ai-multi-instance.git
```

```powershell
git fetch upstream
```

```powershell
git log --oneline HEAD..upstream/main
```

Reporte les changements un par un, après avoir vérifié qu'ils ne sont pas déjà là : pas de fusion en bloc. Puis mets à jour `UPSTREAM_VERSION`, et conserve les mentions MIT.
