# Convertir une vidéo

Dans le catalogue ou la famille **Fichiers**, ouvrez **Convertir une vidéo**.

1. Déposez la vidéo ou cliquez sur **Choisir des vidéos…**. Après lecture, vérifiez le nom du fichier, le format, le codec et les dimensions. La durée apparaît lorsqu’elle est connue.
2. Choisissez le **Format de sortie**, puis l’**Encodage vidéo**. Pour convertir un ancien fichier AVI ou WMV en MP4, vous pouvez garder **MP4** et **H.264**, présélectionnés. Laissez la qualité sur **Équilibrée** ou choisissez **Fichier plus petit** ou **Qualité élevée**.
3. Cliquez sur **Convertir et enregistrer…** et indiquez où placer la copie. La page affiche la progression et permet d’**Annuler** la conversion. Une fois la copie enregistrée, cliquez sur **Ouvrir le dossier** pour la retrouver.

## Formats de sortie

| Format de sortie | Encodages vidéo | Encodage du son |
| --- | --- | --- |
| MP4 | H.264, H.265 (HEVC), AV1 | AAC |
| MKV | H.264, H.265 (HEVC), AV1, VP9 | AAC |
| WebM | VP9, AV1 | Opus |
| MOV | H.264, H.265 (HEVC) | AAC |
| AVI | MPEG-4 Part 2, Motion JPEG | MP3 |
| WMV | Windows Media Video 8, Windows Media Video 7 | WMA |

L’outil convertit la piste vidéo principale et les pistes audio. Il accepte également les vidéos muettes. Les sorties AVI et WMV ramènent le son multicanal en stéréo. Si des sous-titres, des pièces jointes ou d’autres pistes vidéo seront écartés, un avertissement permet de revenir sur le choix avant l’enregistrement. La conversion s’effectue hors ligne avec le seul fichier **Toolbox.exe**, sous Windows 10 ou 11 compatible x64. [Moteur vidéo embarqué](../../vendor/FFmpeg/ORIGINE.md)

## Convertir plusieurs vidéos

Déposez plusieurs vidéos ensemble, ou cliquez sur **Choisir des vidéos…**. Dans la même boîte de dialogue, maintenez **Ctrl** pour choisir des fichiers séparés ou **Maj** pour sélectionner une série de fichiers consécutifs.

- **Ajouter des fichiers…** complète la sélection. Vous pouvez aussi déposer d’autres fichiers sur la zone source. Les nouveaux fichiers sont ajoutés à la fin, dans l’ordre reçu. Un chemin déjà présent est ignoré.
- **Remplacer la sélection…** ouvre la boîte de dialogue pour choisir les fichiers d’un nouveau lot.
- Pour retirer des fichiers du lot, sélectionnez leurs lignes puis cliquez sur **Retirer de la sélection** ou appuyez sur **Suppr**. Si vous retirez toutes les lignes, vous retrouvez la zone de dépôt vide.

Choisissez un format, un encodage et une qualité pour tout le lot. Cliquez sur **Convertir le lot…** et indiquez le dossier de destination. Chaque ligne affiche le pourcentage converti lorsque la durée est connue et atteint 100 % une fois la copie enregistrée.

Les copies reprennent le nom d’origine avec la nouvelle extension. Si un nom est déjà utilisé, Toolbox ajoute **(2)**, **(3)**, etc. Un fichier illisible est signalé et le lot continue. **Annuler** arrête le traitement et conserve les copies déjà terminées.

## Après la conversion

La barre au bas de la fenêtre permet de suivre le fichier en cours et d’annuler le traitement, même en faisant défiler la liste. Le bilan indique combien de copies ont été enregistrées. Cliquez sur **Ouvrir le dossier** pour les retrouver.

Si le lot s’est arrêté ou si un fichier a échoué, consultez le motif sur sa ligne. Après avoir corrigé le problème, cliquez sur **Reprendre les fichiers restants**. Toolbox reprend les mêmes réglages et conserve les copies réussies. Si le dossier de sortie est devenu inaccessible, vous pouvez en choisir un autre pour les fichiers restants.

Pour enchaîner avec d’autres fichiers, cliquez sur **Nouveau lot**. Le sélecteur accepte plusieurs fichiers à la fois. Les réglages compatibles sont conservés. Si vous fermez le sélecteur avec **Annuler**, le bilan reste affiché.

[Retour au catalogue](../../README.md)
