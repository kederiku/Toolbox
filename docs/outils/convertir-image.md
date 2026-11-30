# Convertir une image

Dans le catalogue ou la famille **Fichiers**, ouvrez **Convertir une image**.

1. Déposez votre image ou cliquez sur **Choisir des images…**. Après lecture, vérifiez le nom du fichier, son format, ses dimensions et le nombre d’images. Un aperçu apparaît lorsqu’il est disponible.
2. Choisissez le **Format de sortie**. Le nom proposé pour la copie suit le format sélectionné.
3. Cliquez sur **Convertir et enregistrer…**, puis indiquez où placer la copie. Pendant le traitement, vous pouvez cliquer sur **Annuler**. Une fois la copie enregistrée, cliquez sur **Ouvrir le dossier** pour la retrouver dans l’Explorateur Windows.

La conversion fonctionne hors ligne dès le premier lancement avec le seul fichier **Toolbox.exe**.

## Choisir le format de sortie

La liste propose 50 sorties, dont JPEG, PNG, WebP, GIF, AVIF, JPEG XL, TIFF, BMP, ICO, PDF et SVG. Les photos HEIC et HEIF sont acceptées en entrée et peuvent par exemple être enregistrées en JPEG. Un export SVG incorpore les pixels de l’image dans le document. Une icône est réduite si nécessaire pour tenir dans 256 × 256 pixels. En JPEG, les zones transparentes prennent un fond blanc.

Pour conserver les images successives d’une animation, choisissez par exemple GIF, WebP, AVIF ou JPEG XL. En passant à un format fixe, confirmez l’enregistrement de la première image. Le moteur intégré travaille en 8 bits par canal. Le PNG animé (APNG) et certaines compressions propriétaires nécessitent d’autres décodeurs. [Formats d’ImageMagick](https://imagemagick.org/formats/)

## Convertir plusieurs images

Déposez plusieurs images ensemble, ou cliquez sur **Choisir des images…**. Dans la même boîte de dialogue, maintenez **Ctrl** pour choisir des fichiers séparés ou **Maj** pour sélectionner une série de fichiers consécutifs.

- **Ajouter des fichiers…** complète la sélection. Vous pouvez aussi déposer d’autres fichiers sur la zone source. Les nouveaux fichiers sont ajoutés à la fin, dans l’ordre reçu. Un chemin déjà présent est ignoré.
- **Remplacer la sélection…** ouvre la boîte de dialogue pour choisir les fichiers d’un nouveau lot.
- Pour retirer des fichiers du lot, sélectionnez leurs lignes puis cliquez sur **Retirer de la sélection** ou appuyez sur **Suppr**. Si vous retirez toutes les lignes, vous retrouvez la zone de dépôt vide.

Choisissez un format commun, puis cliquez sur **Convertir le lot…** et indiquez le dossier de destination. Pour conserver les animations, choisissez par exemple GIF ou WebP.

Chaque barre suit la lecture, la conversion et l’enregistrement jusqu’à 100 %. Les copies reprennent le nom d’origine avec la nouvelle extension. Si un nom est déjà utilisé, Toolbox ajoute **(2)**, **(3)**, etc. Un fichier illisible est signalé et le lot continue. **Annuler** arrête le traitement et conserve les copies déjà terminées.

## Après la conversion

La barre au bas de la fenêtre permet de suivre le fichier en cours et d’annuler le traitement, même en faisant défiler la liste. Le bilan indique combien de copies ont été enregistrées. Cliquez sur **Ouvrir le dossier** pour les retrouver.

Si le lot s’est arrêté ou si un fichier a échoué, consultez le motif sur sa ligne. Après avoir corrigé le problème, cliquez sur **Reprendre les fichiers restants**. Toolbox reprend les mêmes réglages et conserve les copies réussies. Si le dossier de sortie est devenu inaccessible, vous pouvez en choisir un autre pour les fichiers restants.

Pour enchaîner avec d’autres fichiers, cliquez sur **Nouveau lot**. Le sélecteur accepte plusieurs fichiers à la fois. Les réglages compatibles sont conservés. Si vous fermez le sélecteur avec **Annuler**, le bilan reste affiché.

[Retour au catalogue](../../README.md)
