# Connexions sortantes

Pour savoir avec qui un programme communique, ouvrez **Réseau → Connexions sortantes** et cliquez sur **Démarrer la surveillance** avant de reproduire l’activité à examiner. Windows peut demander l’autorisation d’exécuter le collecteur. La page affiche les envois TCP et UDP vers Internet et le réseau local.

Cherchez le nom du programme, un domaine ou une adresse IP. Sélectionnez une ligne pour voir le chemin du programme quand il est disponible, ses identifiants de processus, les adresses, les ports, les protocoles et les octets envoyés. **Alertes uniquement** affiche les destinations qui méritent un examen.

## Identifier le site

La colonne **Destination** affiche l’adresse IP du serveur ou, quand il est disponible, le domaine avec son adresse en dessous. Le détail précise « domaine associé par DNS » quand le même programme vient de demander sa résolution à Windows. Si plusieurs sites partagent l’IP et que l’association est ambiguë, le détail indique « domaine indéterminé ». Un navigateur qui utilise son propre DNS, un VPN ou un proxy peut limiter l’identification du site final. Le contenu d’un transfert HTTPS reste chiffré.

## Comprendre une alerte

- **Destination signalée.** Toolbox compare sur le PC les domaines à la liste d’hameçonnage de CERT Polska, et les IP aux plages de réseaux signalées par le Spamhaus Project. Le détail précise la correspondance et la date de la liste. Une liste indisponible ou ancienne est indiquée. La couverture dépend des signalements de chaque source. [CERT Polska](https://cert.pl/en/warning-list/) · [Spamhaus DROP](https://www.spamhaus.org/blocklists/do-not-route-or-peer/)
- **Envoi inhabituel.** Dans les premières 24 heures suivant la découverte d’une destination pour ce programme, un envoi est signalé si son total sur cinq minutes atteint à la fois 10 Mo et trois fois la référence habituelle. Ouvrez la ligne pour comparer les deux volumes. Un premier envoi de sauvegarde, par exemple, peut légitimement déclencher ce signalement.
- **Apprentissage en cours.** La référence utilise au moins douze tranches complètes de cinq minutes avec activité, réparties sur deux sessions antérieures. Pour chaque tranche, Toolbox retient le plus grand volume envoyé par le programme à une destination, puis calcule le 90ᵉ percentile de ces observations. En cas de mesure partielle, Toolbox écarte les tranches touchées par la perte d’événements. La vérification des listes fonctionne dès qu’elles sont disponibles.

## Consulter les sessions précédentes

Cliquez sur **Arrêter**, quittez la page ou fermez Toolbox pour terminer la collecte. À la prochaine ouverture, choisissez une date dans **Session**. L’historique conserve trente jours de mesures dans le dossier `%LOCALAPPDATA%\AtelierPC\Connexions` du compte qui a démarré Toolbox. **Effacer l’historique local…** supprime les sessions et réinitialise l’apprentissage.

La surveillance couvre les programmes de ce compte et les services Windows des comptes système intégrés. Les listes de menaces sont téléchargées en bloc. L’historique des programmes et des destinations reste sur le PC.
