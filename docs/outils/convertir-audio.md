# Convertir un fichier audio

Dans le catalogue ou la famille **Fichiers**, ouvrez **Convertir un fichier audio**.

1. Déposez votre fichier ou cliquez sur **Choisir des fichiers audio…**. Vous pouvez aussi déposer une vidéo pour en extraire le son. Après lecture, vérifiez le nom de la source, la fréquence d’échantillonnage et les canaux audio.
2. Choisissez le **Format de sortie**. **MP3** et la qualité **Équilibrée** sont présélectionnés. Si le fichier contient plusieurs pistes audio, choisissez la **Piste à convertir**. Le réglage **Qualité** apparaît pour les formats à compression réglable.
3. Cliquez sur **Convertir et enregistrer…** pour choisir le nom et le dossier de la copie. Suivez la progression ou cliquez sur **Annuler** pour interrompre la conversion. À la fin, cliquez sur **Ouvrir le dossier** pour retrouver la copie.

Le convertisseur fonctionne hors ligne sur Windows compatible x64 avec le moteur déjà intégré à l’exécutable.

## Formats et qualité

| Usage | Sorties proposées |
| --- | --- |
| Musique et livres audio | MP3, M4A (AAC ou Apple Lossless), M4B, AAC (ADTS ou LOAS/LATM), Ogg Vorbis, Ogg Opus, WMA, MP2, WebM audio |
| Audio PCM et compression sans perte | WAV, FLAC, AIFF, WavPack, True Audio, Ogg FLAC, Matroska audio (FLAC), CAF, AU, Sony Wave64, IRCAM, SoX |
| Voix et formats spécialisés | Dolby Digital (AC3), Dolby Digital Plus (EAC3), Speex, AMR, AMR-WB, GSM, SBC, Creative Voice (VOC), CRI ADX |

En entrée, le moteur accepte aussi des formats comme Monkey’s Audio (APE), Musepack, TAK, Shorten, DSD (DSF), ainsi que des modules musicaux MOD, XM, S3M et IT. La lecture dépend de l’encodage contenu dans le fichier. Les formats destinés à la voix, comme AMR et GSM, utilisent du son mono. Pour conserver la précision d’un WAV entier 32 bits, choisissez WAV ou WavPack.

## Convertir plusieurs fichiers audio

Déposez plusieurs fichiers audio ensemble, ou cliquez sur **Choisir des fichiers audio…**. Dans la même boîte de dialogue, maintenez **Ctrl** pour choisir des fichiers séparés ou **Maj** pour sélectionner une série de fichiers consécutifs.

- **Ajouter des fichiers…** complète la sélection. Vous pouvez aussi déposer d’autres fichiers sur la zone source. Les nouveaux fichiers sont ajoutés à la fin, dans l’ordre reçu. Un chemin déjà présent est ignoré.
- **Remplacer la sélection…** ouvre la boîte de dialogue pour choisir les fichiers d’un nouveau lot.
- Pour retirer des fichiers du lot, sélectionnez leurs lignes puis cliquez sur **Retirer de la sélection** ou appuyez sur **Suppr**. Si vous retirez toutes les lignes, vous retrouvez la zone de dépôt vide.

Choisissez un format commun, puis cliquez sur **Convertir le lot…** et indiquez le dossier de destination. Pour chaque fichier, Toolbox convertit la piste par défaut ou, à défaut, la première piste audio disponible.

Chaque ligne affiche le pourcentage converti lorsque la durée est connue et atteint 100 % une fois la copie enregistrée. Les copies reprennent le nom d’origine avec la nouvelle extension. Si un nom est déjà utilisé, Toolbox ajoute **(2)**, **(3)**, etc. Un fichier illisible est signalé et le lot continue. **Annuler** arrête le traitement et conserve les copies déjà terminées.

## Après la conversion

La barre au bas de la fenêtre permet de suivre le fichier en cours et d’annuler le traitement, même en faisant défiler la liste. Le bilan indique combien de copies ont été enregistrées. Cliquez sur **Ouvrir le dossier** pour les retrouver.

Si le lot s’est arrêté ou si un fichier a échoué, consultez le motif sur sa ligne. Après avoir corrigé le problème, cliquez sur **Reprendre les fichiers restants**. Toolbox reprend les mêmes réglages et conserve les copies réussies. Si le dossier de sortie est devenu inaccessible, vous pouvez en choisir un autre pour les fichiers restants.

Pour enchaîner avec d’autres fichiers, cliquez sur **Nouveau lot**. Le sélecteur accepte plusieurs fichiers à la fois. Les réglages compatibles sont conservés. Si vous fermez le sélecteur avec **Annuler**, le bilan reste affiché.

[Retour au catalogue](../../README.md)
