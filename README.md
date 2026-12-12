# WakfuFocus

Petit outil Windows pour jouer à **Wakfu en multicompte** sans jongler entre les fenêtres.

Quand c'est le tour d'un de tes personnages, sa fenêtre passe au premier plan. Un compteur animé par-dessus le jeu affiche les dégâts, l'XP, les kamas et le butin, en lisant le journal de chat que Wakfu écrit lui-même.

![Le compteur pendant un combat, puis le résumé](docs/nouveau-design.gif)

> ✅ **WakfuFocus ne joue jamais à ta place.** Il ne clique pas, n'appuie sur aucune touche dans le jeu, ne modifie aucun fichier de Wakfu et ne lit pas la mémoire du jeu. Il change seulement la fenêtre au premier plan et lit le fichier de chat.

## Fonctions

**Changement de fenêtre**
- Passe tout seul sur le personnage dont c'est le tour (grâce au titre de la fenêtre Wakfu, ou en option en regardant une petite zone de l'écran).
- Raccourci « fenêtre suivante » au clavier ou sur un bouton latéral de souris, une touche par personnage (jusqu'à 6), Ctrl+F1 à F6.
- Rangement des fenêtres : empilées, côte à côte ou une par écran.

**Compteur animé par-dessus le jeu**
- Chiffres et barres qui s'animent en douceur, une couleur par personnage, ennemis en gris.
- Bouton **Combat / Session** : le combat en cours, ou le total depuis le lancement.
- Dégâts par personnage, avec soins, armure, invocations et dégâts reçus en pastilles.
- XP par heure et temps avant le prochain niveau.
- Kamas des combats (ou, en option, le solde : ventes et achats compris).
- Butin coloré selon la rareté, avec le niveau des équipements et le métier qui utilise chaque ressource.
- Juste avec deux clients ouverts : les deux Wakfu écrivent dans le même fichier et s'écrasent des lignes, WakfuFocus les récupère quand même.

![Le compteur en jeu](docs/en-jeu.png)

**Combats**
- Résumé animé à la fin de chaque combat : victoire, meilleur personnage, part de chacun, XP, kamas et butin.
- **Historique** des 50 derniers combats : nom des monstres, onglets Dégâts / Soins / Armure / Subis, détail des sorts de chaque personnage, butin et records.

![Historique des combats](docs/historique-v3.png)

**Alertes et confort**
- Alerte drop rare (à partir de Mythique, Légendaire, Relique ou Épique).
- Alerte message privé ou proposition d'échange.
- Notifications en haut de l'écran du jeu, à côté du compteur ou façon Windows.
- Équipes enregistrées : noms, touches et rangement rechargés en un clic.
- Prévient quand une nouvelle version sort (une vérification par jour, désactivable).

Tous les réglages sont dans une seule fenêtre à 4 onglets, s'appliquent tout de suite, et l'onglet Compteur montre un **aperçu** en direct.

![Réglages du compteur avec l'aperçu](docs/reglages-compteur-v3.png)

## Installation

1. Télécharge `WakfuFocus.exe` dans la section **Releases**, à droite de cette page.
2. Lance-le. Windows SmartScreen peut afficher un avertissement (programme non signé) : **Informations complémentaires** puis **Exécuter quand même**. Tu peux aussi le compiler toi-même (voir plus bas).
3. Lance tes Wakfu : les personnages sont détectés tout seuls.

Les réglages sont enregistrés dans `%APPDATA%\WakfuFocus\`.

## Astuce Wakfu

Pour que ton deuxième compte rejoigne les combats tout seul, utilise l'option **officielle** du jeu : mets tes personnages dans le même groupe, puis Options → Jeu → Combat → « Rejoindre automatiquement les combats de groupe », ou tape `/autojoin on`.

## Données du jeu

Les raretés, niveaux et recettes viennent des [données officielles publiées par Ankama](https://www.wakfu.com/fr/forum/590-outils/416762-donnee-json). WakfuFocus les télécharge directement chez Ankama sur ton PC : elles ne sont pas incluses dans ce dépôt.

WAKFU MMORPG : © 2012-2026 Ankama Studio. Tous droits réservés.

## Limites

- Windows uniquement.
- Le compteur lit les messages du jeu **en français**.
- Les monstres sont reconnus comme « tout ce qui n'est pas un de tes persos » : en groupe avec d'autres joueurs, leurs noms peuvent apparaître dans la liste des adversaires.

## Compiler soi-même (optionnel)

Pas besoin d'installer quoi que ce soit, Windows contient déjà le compilateur C# : lance `build.bat`, `WakfuFocus.exe` est créé à la racine du dossier.

## Licence

MIT. Tu fais ce que tu veux du code, sans garantie.

*Projet de fan, non affilié à Ankama. WAKFU est une marque d'Ankama.*
