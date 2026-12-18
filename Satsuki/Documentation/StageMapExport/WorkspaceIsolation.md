# TP SS-MVP-F.1 — Isolation du Decor Manager

## Comportement

- Le dock démarre verrouillé si l'onglet actif n'est pas `res://addons/decor_manager/DecorManager.tscn`.
  Cliquer **Open / return to Decor Manager** pour ouvrir (ou retrouver) la scène existante.
- `SceneManager` identifie la racine par son chemin ET son instance, et ne crée le groupe
  `__DecorManagerPreview` que dans cette scène. Aucun `ResourceSaver.Save` ne réécrit le TSCN.
- Le décor chargé, les points d'apparition, les caméras/cibles Lobby et Arcade et le rectangle
  de joueurs sont rattachés au groupe. Les marqueurs ont pour Owner la seule racine dédiée,
  afin de conserver la sélection et les transformations 3D natives. Le décor n'a pas d'Owner.
- Hors de l'onglet dédié, le dock est verrouillé et le groupe est masqué. Chaque mutation
  vérifie aussi le contexte au moment de son exécution : changer de scène entre deux
  frames ne peut pas rediriger l'ajout vers une autre racine. Le gizmo de spawn vérifie
  l'appartenance au groupe, pas uniquement le nom du nœud.
- Un aller-retour entre onglets conserve le profil de travail et les transformations.
  Fermer réellement l'onglet ou désactiver le plugin détruit le contexte temporaire :
  sauvegarder le profil via le dock avant fermeture, puis le recharger.
- Ne pas enregistrer les indicateurs temporaires dans le TSCN via Ctrl+S. Si le groupe
  marqué a été enregistré par erreur dans la scène dédiée, il sera recréé au prochain
  rattachement. Les scènes étrangères (y compris les éventuels anciens marqueurs déjà
  enregistrés dans celles-ci) ne sont jamais nettoyées automatiquement.
- Aucun changement des modèles SQLite, du contrat JSON/PNG ou du service StageMapExporter.
  Le format des anciens profils reste à vérifier par la recette.

## Recette de non-régression à réaliser dans Godot .NET (Windows, puis Linux)

Avant les tests, sauvegarder les profils de travail et ouvrir une scène indépendante
sans indicateurs existants. Si des indicateurs de l'ancienne version ont déjà été
enregistrés dans une autre scène, les identifier et les retirer manuellement après
vérification (ne pas supprimer sur le seul critère du nom d'un nœud).

| ID | Action | Résultat attendu |
| --- | --- | --- |
| ISO-01 | Activer le plugin avec une scène étrangère active. | Le dock reste verrouillé; aucun nœud ajouté; aucun changement au TSCN. |
| ISO-02 | Cliquer Open / return to Decor Manager. | La scène dédiée s'ouvre; un groupe de preview, deux caméras, deux cibles, une zone. |
| ISO-03 | Charger StageTEST, ajouter deux spawns, déplacer/faire tourner des marqueurs. | Groupe dédié uniquement; données et labels synchronisés; décor visible. |
| ISO-04 | Basculer vers deux autres onglets 3D; tenter d'utiliser le dock. | Aucune caméra, cible, zone, sprite, label, ni gizmo du plugin dans ces scènes; commandes verrouillées. |
| ISO-05 | Revenir dans Decor Manager. | Même profil, décor, spawns, positions et tailles; pas de doublon; le mesh du rectangle est toujours présent. |
| ISO-06 | Supprimer un spawn, puis créer un profil neuf. | Aucun accès à un nœud libéré; aucun doublon; configuration par défaut restaurée. |
| ISO-07 | Charger deux fois le même profil, puis charger un autre décor. | Un seul décor courant sous le groupe; coordonnées des spawns conformes au profil et pas de dérive. |
| ISO-08 | Ouvrir un dialogue de chargement/export, changer d'onglet (si possible). | Dialogue fermé ou opération refusée hors contexte. Un export déjà en cours reste isolé dans son SubViewport. |
| ISO-09 | Sauvegarder le profil via le dock, fermer l'onglet, rouvrir et recharger. | Un seul groupe recréé, profil restauré. Aucune modification des autres onglets. |
| ISO-10 | Désactiver/réactiver l'addon. | Nettoyage limité au groupe possédé; aucun nœud étranger supprimé. |
| ISO-11 | Exporter JSON + PNG. | Les deux fichiers sont générés depuis la scène source enregistrée, sans les indicateurs du dock; valider avec Test-StageMapExport.ps1. |
| ISO-12 | Comparer les scènes étrangères avant/après (arbre et git diff). | Aucun nœud de prévisualisation ajouté; aucun changement inattendu des fichiers. |

Pour ISO-03, charger aussi un ancien profil contenant des positions/rotations non nulles,
et vérifier que la position du parent du spawn, son label et les données sauvegardées
correspondent. Pour ISO-05, tester le rectangle et les caméras après plusieurs allers-retours.

## Vérifications automatisées disponibles

Depuis la racine du dépôt, avec Godot standard :

```sh
godot --headless --path Satsuki-Tools/DecorManagerIsolationTest --script test.gd
godot --headless --path Satsuki-Tools/StageMapGeometryTest --script test.gd
```

Le premier test vérifie les primitives Godot (parent, Owner, conservation lors
d'un retrait/rattachement et nettoyage sélectif). Il ne lance pas le code C# du plugin
et ne simule pas les vrais onglets de l'éditeur. Le second contrôle la projection
orthographique existante. Les deux tests ont passé sous Godot standard 4.8.
La compilation C# et la recette ISO-01 à ISO-12 restent indispensables avant PASS
fonctionnel : le SDK .NET et l'éditeur Godot .NET n'étaient pas disponibles sur la machine de vérification.
