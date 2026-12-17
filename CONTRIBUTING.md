# Contribuer

```powershell
python -m unittest discover
```

`build.bat` compile `MultiClaude.exe`. La CI lance les tests sous Python 3.9 et 3.12 et compile l'exe à chaque push et pull request.

## Publier une version

La version de Multi-Claude est `MANAGER_VERSION` dans `engine.py`. Le tag, le nom du ZIP et la version proposée aux utilisateurs en découlent.

1. Dans un même commit sur `main` :
   - augmente `MANAGER_VERSION` (`X.Y.Z`) ;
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

La vérification a lieu au démarrage du gestionnaire en console (`main.py`) ; l'îlot ne la fait pas.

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
