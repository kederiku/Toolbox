# Workflow Git et GitHub Actions

Les changements arrivent sur `main` par une pull request (PR). Après chaque fusion, GitHub Actions compile et teste **Toolbox.exe**, puis crée le tag et publie la release avec cet exécutable.

## Proposer un changement

Depuis une copie du dépôt, créez une branche à partir de la dernière version de `main`. Adaptez le nom de la branche au changement proposé. Cet exemple sert à modifier le README.

```powershell
git fetch origin
git switch -c docs/clarifier-aide origin/main
```

Après vos modifications, vérifiez le diff puis ajoutez les fichiers concernés. Pour un changement du logiciel, les [commandes de compilation et de test](developpement.md) permettent de reproduire le contrôle Windows en local.

```powershell
git diff
git add -- README.md
git diff --staged
git commit -m "Clarifier l’aide dans le README"
git push -u origin HEAD
```

Sur GitHub, ouvrez **Compare & pull request**. Choisissez `main` comme branche de destination et votre branche comme source. Dans la description, indiquez ce qui change et comment vous l’avez vérifié.

## Vérifier et fusionner la PR

Le workflow **Compiler et tester Toolbox** se lance à chaque push et à l’ouverture ou à la mise à jour d’une PR. Dans l’onglet **Checks** de la PR, le contrôle obligatoire **windows** compile `Toolbox.exe` et exécute les tests. En cas d’échec, ouvrez l’étape en rouge pour lire son journal. Poussez la correction sur la même branche pour relancer les contrôles. [Fichier du workflow](../.github/workflows/toolbox.yml)

La protection de `main` exige une PR à jour avec la branche cible et un contrôle **windows** réussi. Le nombre d’approbations exigé est fixé à zéro, ce qui permet au mainteneur de fusionner sa propre PR. GitHub bloque les envois forcés et la suppression de `main`.

Si `main` a avancé, cliquez sur **Update branch** dans la PR ou intégrez les changements depuis votre branche de travail avec les commandes ci-dessous. En cas de conflit, résolvez les fichiers concernés et terminez la fusion avant de pousser. Une fois les contrôles validés sur la révision à jour, utilisez le bouton de fusion de la PR.

```powershell
git fetch origin
git merge origin/main
git push
```

Pour essayer une compilation, ouvrez son exécution dans **Actions** puis téléchargez l’archive **Toolbox-Windows** dans **Artifacts**. Pour lancer une vérification à la demande, choisissez **Actions → Compiler et tester Toolbox → Run workflow**.

## Publier une version de Toolbox

Chaque fusion sur `main` reçoit un numéro. La première release automatique est **1.8.0**. Les suivantes deviennent **1.8.1**, **1.8.2**, etc. Pour ouvrir une nouvelle série, modifiez [VERSION](../VERSION) dans la PR correspondante, par exemple en `1.9.0`. Choisissez une valeur supérieure à la dernière version publiée.

Le script de compilation et Visual Studio calculent le numéro à partir du nombre de commits sur la ligne principale depuis le dernier changement de `VERSION`. Utilisez un clone avec l’historique complet pour reproduire une version publiée. Un dossier de sources sans Git utilise le numéro de base.

Après réussite du contrôle **windows** sur `main`, la tâche **Publier Toolbox.exe** vérifie l’empreinte du fichier compilé, crée le tag sur le commit testé et joint l’exécutable à la release. Si cette tâche échoue, relancez-la depuis **Actions**. Une nouvelle tentative pour le même commit retrouve le même numéro. [Versions publiées](https://github.com/kederiku/Toolbox/releases) · [Téléchargement de la dernière version](https://github.com/kederiku/Toolbox/releases/latest/download/Toolbox.exe)
