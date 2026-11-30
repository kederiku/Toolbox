---
name: Toolbox
description: Catalogue et outils de bureau pour Windows, organisés autour d’un plan de travail clair.
colors:
  accent: "#006A55"
  accent-survol: "#005945"
  accent-appui: "#004334"
  accent-doux: "#E7F2EC"
  accent-ligne: "#A4C7B7"
  selection: "#D9E9DF"
  selection-texte: "#064C40"
  rail: "#F5F3EE"
  surface: "#FFFFFF"
  texte: "#232A28"
  texte-secondaire: "#52605A"
  filet: "#D2D6CF"
  bord-champ: "#839087"
  inactif: "#EAEBE7"
  inactif-texte: "#56615C"
  succes: "#24624E"
  succes-fond: "#EAF6F0"
  succes-filet: "#AFD6C1"
  attention: "#835113"
  attention-fond: "#FFF3DC"
  attention-filet: "#E3C595"
typography:
  catalogue:
    fontFamily: "Segoe UI"
    fontSize: "36px"
    fontWeight: 600
  page:
    fontFamily: "Segoe UI"
    fontSize: "32px"
    fontWeight: 600
  famille:
    fontFamily: "Segoe UI"
    fontSize: "21px"
    fontWeight: 600
  panneau:
    fontFamily: "Segoe UI"
    fontSize: "19px"
    fontWeight: 600
  outil:
    fontFamily: "Segoe UI"
    fontSize: "16px"
    fontWeight: 400
  corps:
    fontFamily: "Segoe UI"
    fontSize: "14px"
    fontWeight: 400
  libelle:
    fontFamily: "Segoe UI"
    fontSize: "13px"
    fontWeight: 600
rounded:
  controle: "4px"
  navigation: "5px"
  recherche: "6px"
spacing:
  panneau: "18px"
  marge-etroite: "14px"
  marge-large: "26px"
  entre-colonnes: "30px"
components:
  action-primaire:
    backgroundColor: "{colors.accent}"
    textColor: "{colors.surface}"
    rounded: "{rounded.controle}"
    padding: "8px 14px"
  action-secondaire:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.texte}"
    rounded: "{rounded.controle}"
    padding: "8px 14px"
  champ:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.texte}"
    rounded: "{rounded.controle}"
    padding: "6px 9px"
  navigation-active:
    backgroundColor: "{colors.selection}"
    textColor: "{colors.selection-texte}"
    padding: "6px 10px"
    rounded: "{rounded.navigation}"
  ligne-outil:
    textColor: "{colors.texte}"
    typography: "{typography.outil}"
    padding: "9px 38px 9px 12px"
  panneau:
    backgroundColor: "{colors.surface}"
    rounded: "{rounded.controle}"
    padding: "18px 20px"
  depot-conversion:
    backgroundColor: "{colors.rail}"
    rounded: "{rounded.controle}"
    padding: "16px 14px"
  source-conversion:
    backgroundColor: "{colors.surface}"
    padding: "16px 14px"
---

## Overview

**Plan de travail**

Le rail ivoire rassemble la recherche, les familles et les commandes de session. Sur la surface blanche, les noms d’outils s’alignent après leurs pictogrammes. Une fois l’outil ouvert, le même vert relie le choix fait dans le menu à l’action proposée dans le formulaire.

- Des listes à filets fins pour parcourir les familles.
- Des panneaux blancs pour réunir les réglages d’une opération.
- Un libellé lisible au clavier comme à la souris.

## Colors

Le vert profond marque les pictogrammes du catalogue, le focus et l’action principale. Le lien actif du rail emploie son propre couple fond–texte. Les légendes et les décomptes emploient le texte secondaire. Dans les résultats de conversion, le vert accompagne une opération terminée et l’ambre une opération à vérifier.

**Repère de sélection.** Dans le catalogue, signaler la ligne ciblée par un fond pâle et une barre verte sur le bord gauche.

## Typography

Segoe UI compose les titres, les commandes et les explications. Les titres de famille sont demi-gras et leur décompte, placé sur la même ligne, reste en graisse normale. Les pictogrammes proviennent de Segoe MDL2 Assets. Le symbole de Toolbox est un tracé WPF.

## Layout

Les distances sont des unités logiques WPF (DIP). Dans les jetons, `1px` représente 1 DIP. La fenêtre s’ouvre à 1150 × 795 DIP dans la limite de la zone disponible. Sa taille minimale est de 415 × 390 DIP.

À partir de 875 DIP de largeur de fenêtre, le menu occupe 258 DIP à gauche. En dessous, « Menu » ouvre un volet de 280 DIP. La recherche et le sélecteur de famille se retrouvent dans le catalogue. Le corps de page prend une marge latérale de 26 DIP, ramenée à 14 DIP lorsque sa zone disponible passe sous 600 DIP.

À partir de 700 DIP de largeur **du catalogue**, deux colonnes égales séparent Fichiers des trois autres familles, avec 30 DIP entre elles. Sous ce seuil, les familles s’empilent. Sous 510 DIP, le titre du catalogue passe de 36 à 29 DIP. Le titre d’un outil passe de 32 à 26 DIP lorsque sa zone de contenu passe sous 600 DIP.

## Elevation & Depth

Le rail se distingue par son fond ivoire et son bord droit. Les lignes du catalogue portent un filet inférieur. Les panneaux du filigrane et du nettoyeur de métadonnées ont un contour continu d’un DIP. Dans les trois convertisseurs, des filets horizontaux encadrent la source sélectionnée et séparent les réglages de la commande de conversion.

## Shapes

Les boutons, champs et panneaux ont des angles de 4 DIP. Les liens du menu ont des angles de 5 DIP, le champ de recherche de 6 DIP. Les lignes du catalogue gardent un bord droit jusqu’au filet.

## Components

| Élément WPF | Usage et comportement |
| --- | --- |
| `Action` et `PrimaryAction` | L’action principale porte du texte blanc sur fond vert. L’action secondaire garde un fond blanc et un contour. Au clavier, le contour de focus vert de 2 DIP est doublé d’un trait blanc de 1 DIP. |
| `TextBox` | Le champ a un contour gris-vert qui devient vert au focus. La recherche du catalogue réunit la loupe, la saisie et le raccourci Ctrl+K dans un seul cadre. |
| `MenuLink` et `FamilyToggle` | Un fond vert pâle et un texte demi-gras désignent la destination active. Le chevron indique si la famille est dépliée. |
| `CatalogCardButton` et `CatalogFavoriteButton` | La ligne entière ouvre l’outil. L’étoile possède sa propre cible de 32 × 32 DIP. Elle apparaît au survol ou au focus de la ligne et reste visible si l’outil est favori. |
| `Card` et `ConverterPane` | Un panneau réunit les contrôles d’une étape. Pour le filigrane et le nettoyage des métadonnées, le dépôt vert pâle accompagne le panneau de réglages. |
| `MediaSourceDrop` | Dans les convertisseurs d’image, de vidéo et d’audio, un dépôt ivoire à contour discontinu occupe toute la largeur. À vide, il présente uniquement le choix et le dépôt des fichiers. Au glisser-déposer, le fond devient vert pâle et le contour s’épaissit. |
| `MediaSourceSummary` | Après sélection, le dépôt devient un résumé blanc. Le nom et les caractéristiques se lisent à côté de la vignette réelle de l’image, si disponible, ou du pictogramme du média. « Ajouter des fichiers… » et « Remplacer la sélection… » restent distincts. Un nouveau dépôt ajoute les fichiers à la suite. |
| `BatchList` | Le nombre de fichiers précède une liste ordonnée qui réunit la sélection des lignes et la progression par fichier. « Retirer de la sélection » et la touche Suppr retirent les lignes choisies. Retirer toutes les lignes ramène au dépôt vide. |
| Réglages de sortie | En grande fenêtre, les fichiers occupent la colonne de gauche et leurs réglages celle de droite. En fenêtre étroite, les réglages suivent la liste. L’image propose le format, la vidéo ajoute l’encodage et la qualité. L’audio affiche la piste pour une source multipiste et la qualité pour une compression réglable. |
| Barre de conversion | La barre reste au bas de la fenêtre pendant le défilement. Elle donne accès à la commande de conversion, puis à la progression et à l’annulation. Le bilan conserve les résultats par fichier. Il propose d’ouvrir les dossiers des copies, de reprendre les fichiers restants et de commencer un nouveau lot. |

## Do's and Don'ts

### À faire

- Conserver le nom de l’outil en toutes lettres et autoriser son retour à la ligne.
- Associer à chaque état de résultat un texte qui explique ce que la personne peut faire.

### À éviter

- Éviter les ombres sur les lignes et les panneaux du plan de travail.
- Éviter de faire dépendre l’accès aux favoris du seul survol.
