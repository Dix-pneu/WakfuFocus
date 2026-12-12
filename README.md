# WakfuFocus

Petit outil Windows pour jouer à **Wakfu en multicompte** sans jongler entre les fenêtres.

Quand c'est le tour d'un de tes personnages, sa fenêtre passe automatiquement au premier plan. Il y a aussi un compteur de dégâts, de soins et d'XP par heure qui lit le journal de chat du jeu.

> ✅ **WakfuFocus ne joue jamais à ta place.** Il ne clique pas, n'appuie sur aucune touche dans le jeu, ne modifie aucun fichier de Wakfu et ne lit pas la mémoire du jeu. Il change seulement quelle fenêtre est au premier plan et lit le fichier de chat que Wakfu écrit lui-même.

## Fonctions

**Changement de fenêtre**
- Passe automatiquement sur le personnage dont c'est le tour, en lisant le titre de la fenêtre Wakfu. Aucune calibration n'est nécessaire.
- Mode image optionnel, si besoin.
- Raccourci « fenêtre suivante » au clavier ou sur un bouton latéral de souris.
- Un raccourci par personnage (jusqu'à 6), plus Ctrl+F1 à Ctrl+F6.
- Rangement des fenêtres : empilées, côte à côte, ou une par écran.

**Compteur (overlay)**
- Dégâts par personnage, avec le détail par sort (clic sur le nom).
- Part des invocations, soins donnés, armure donnée, dégâts reçus.
- XP par heure et temps estimé avant le prochain niveau.
- Total de la session, sauvegardé entre deux lancements.
- Ne compte pas les dégâts entre tes propres personnages.
- Gère correctement le multicompte : sans ça, chaque ligne serait comptée deux fois, puisque les deux clients écrivent dans le même fichier.

**Kamas, butin et combats**
- Kamas gagnés et kamas par heure, objets ramassés (les plus fréquents en premier). Chaque section s'active à part.
- Résumé de fin de combat : un petit encadré avec les dégâts de l'équipe, le meilleur perso, l'XP, les kamas et le butin du combat.
- Historique des 50 derniers combats, avec tes records.
- Option « cacher hors combat » (garde les kamas et le butin), transparence réglable, et mode « clics traversants » pour ne pas déplacer le compteur par erreur.

**Autres**
- Équipes enregistrées : noms, touches et rangement sous un nom, à recharger en un clic (menu de l'icône → Équipes).
- Alerte sonore quand un message privé ou une proposition d'échange arrive.
- Avertit quand une nouvelle version est publiée sur GitHub (une vérification par jour, désactivable).
- Lancement automatique avec Windows (option).
- Toutes les options s'activent ou se désactivent dans « Plus d'options ».

## Installation

1. Télécharge `WakfuFocus.exe` dans la section **Releases**, à droite de cette page.
2. Lance-le. Windows SmartScreen peut afficher un avertissement, car le programme n'est pas signé : clique sur **Informations complémentaires** puis **Exécuter quand même**. Si tu préfères, compile-le toi-même (voir ci-dessous).
3. Lance tes Wakfu. Les personnages sont détectés tout seuls.

Les réglages sont enregistrés dans `%APPDATA%\WakfuFocus\`.

## Astuce Wakfu

Pour que ton deuxième compte rejoigne les combats tout seul, utilise l'option **officielle** du jeu : mets tes personnages dans le même groupe, puis active Options → Jeu → Combat → « Rejoindre automatiquement les combats de groupe », ou tape `/autojoin on`.

## Compiler soi-même

Aucune installation n'est nécessaire : Windows contient déjà le compilateur C#.

```
build.bat
```

Le programme `WakfuFocus.exe` est créé à la racine du dossier.

## Limites

- Windows uniquement.
- Le compteur lit le chat de combat du jeu, en français. Si Ankama change le format des messages, il faudra l'adapter.
- Les dégâts indirects (poisons, effets) sont attribués au personnage qui les a appliqués, quand le journal le permet.

## Licence

MIT. Tu fais ce que tu veux du code, sans garantie.

*Projet de fan, non affilié à Ankama. WAKFU est une marque d'Ankama.*