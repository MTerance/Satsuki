# TP SS-MVP-F — Export minimal de decor vers AQW

Contrat d'echange **propose v1**, a valider avec le consommateur AkibaQuizz Web avant de figer son import. Le schema machine-readable est `stage-map.v1.schema.json`. Ne pas confondre cet export de decor avec un BoardLayout, ni avec une version publiee par AQW.

## Perimetre

- Conserver `addons/decor_manager` et les profils SQLite existants. Aucun renommage, migration ou appel REST.
- Ajouter `Export Stage (JSON + PNG)` dans la section du decor. Le bouton n'est actif que dans `DecorManager.tscn` avec un asset de decor selectionne.
- Exporter uniquement la scene source **enregistree sur disque**, et non la scene temporaire Decor Manager ni les modifications non enregistrees. La carte ne contient pas les marqueurs, gizmos ou zones de jeu ajoutes par le dock.
- Geometrie statique visible `MeshInstance3D` et `MultiMeshInstance3D`, materiaux existants, eclairage neutre. Les objets dynamiques, CSG non converti en mesh, sprites 3D, terrains non-mailles, personnages animes, surfaces de viewport, plafonds/toitures a masquer et decors multi-etages ne sont pas pris en charge par ce MVP (les toitures statiques restent visibles). Les scripts de la scene source ne sont jamais ajoutes a l'arbre de rendu.
- Capture dans un `SubViewport` avec monde 3D propre, camera orthographique et cadrage automatique sur les huit coins des AABB transformees, marge de 10 %. Plus grand cote 2048 px. Conservation du ratio, axe horizontal image +X, axe vertical image +Z. Un dossier unique par export, sans ecraser les precedents.

## Utilisation (Windows ou Linux, Godot .NET correspondant au projet)

1. Recuperer la branche `sho/dev/createLobbyMenu`, compiler Satsuki (`dotnet build Satsuki.csproj` depuis `Satsuki/`, puis ouvrir le projet avec Godot .NET).
2. Enregistrer toute modification de la scene source directement dans son onglet Godot. Ouvrir ou revenir a l'onglet `DecorManager.tscn` via **Open / return to Decor Manager** dans le dock, charger le decor via **Load Stage Asset**. Pour le premier test utiliser `res://Scenes/Locations/StageTEST.tscn`.
3. Cliquer **Export Stage (JSON + PNG)**. Choisir un dossier parent hors du projet Godot. Le dialogue de confirmation indique le sous-dossier cree.
4. Ouvrir `stage.png` : la photographie doit montrer le decor du dessus sans outils d'edition. Transmettre les deux fichiers `stage.json` et `stage.png` issus **du meme dossier** a AQW.
5. Depuis `Satsuki/Documentation/StageMapExport`, lancer sous PowerShell :

```powershell
.\Test-StageMapExport.ps1 -ExportFolder 'C:\Exports\StageTEST-...'
```

Sur Linux, utiliser `pwsh -File ./Test-StageMapExport.ps1 -ExportFolder /chemin/vers/export` si PowerShell est installe.

## Contrat propose JSON

| Champ | Sens |
| --- | --- |
| `schemaVersion` | 1, version du format d'echange; pas de la scene. |
| `stageId` | UID Godot existant (`uid://...`) de la scene source, stable dans le projet pour renommages/deplacements conservant son UID. Un identifiant de profil SQLite n'est pas un identifiant de decor inter-applications. |
| `name`, `scenePath` | Nom de fichier sans extension et chemin `res://...` de la scene source. |
| `captureRevision` | SHA-256 calcule sur la representation JSON compacte du premier payload (identite, nom, chemin, map incluant le hash du PNG), sans la date. Traiter comme un jeton opaque de capture; ce n'est pas la version publiee ni un hash de tous les assets 3D. |
| `exportedAtUtc` | Date d'export UTC ISO 8601. |
| `map` | Nom de fichier PNG, dimensions effectives, SHA-256 des octets PNG, bornes du cadrage et orientation. |
| `map.geometryHeightRange` | Hauteurs min/max des maillages visibles. Ni hauteur du sol, ni carte d'altitude. |

Le referentiel AQW reste seul responsable des versions officielles. Il pourra attribuer un ID propre et enregistrer le `stageId` externe; ne pas generer de nouvel UID a chaque export. Ce MVP represente un decor (asset) et une carte, pas un profil Lobby/Arcade particulier; pas de cases, connexions, arenes ou podiums dans ce contrat. Les DTO de plateau seront distincts.

### Correspondance pixel / monde

Coordonnees dans le repere du decor instancie sous une racine d'identite, transform de la racine source inclus. Une unite Godot est traitee comme une unite spatiale (metre par convention, si le decor respecte cette convention). L'image utilise les bords continus : `(0,0)` est le bord haut-gauche et `(widthPx,heightPx)` le bord bas-droit (indices de pixels entiers de 0 a taille-1; utiliser `+0.5` pour le centre d'un pixel).

```
X = minX + u / widthPx  * (maxX - minX)
Z = minZ + v / heightPx * (maxZ - minZ)
u = (X - minX) / (maxX - minX) * widthPx
v = (Z - minZ) / (maxZ - minZ) * heightPx
```

Les bornes representent la surface effectivement photographiee, marge incluse, non l'AABB brute des meshes. AQW doit utiliser ces bornes, pas un ratio d'image suppose. Y reste a determiner dans Stage Studio. L'import devra refuser les bornes inversees, valeurs non finies, ratio incoherent, dimensions reelles PNG differentes et checksum incorrect.

## Recette minimale (a executer dans l'editeur .NET)

| Test | Resultat attendu |
| --- | --- |
| Chargement de StageTEST | Bouton actif dans DecorManager uniquement. |
| Export | Deux fichiers lisibles, script de validation PASS, PNG non vide. |
| Decor asymetrique et tourne | Orientation +X a droite, +Z en bas, pas de recadrage des meshes. |
| Changement d'onglet | Bouton desactive hors Decor Manager; aucun noeud ajoute a un autre onglet par l'export. |
| Export repete | Nouveau dossier; UID conserve et ancien export intact. |
| Modification et sauvegarde du decor source | Nouvelle capture issue de la scene enregistree; hash modifie si le PNG ou les metadonnees spatiales changent. |
| Annulation du dialogue | Aucun fichier cree. |
| Scene vide / export echec | Erreur explicite, pas de paire incomplete annoncee comme valide. |
| Lobby et Arcade | Les fonctionnalites et la persistance existantes restent a verifier. |

Le test de geometrie independant sous `Satsuki-Tools/StageMapGeometryTest` verifie la projection sur cinq ratios avec Godot standard (pas de rendu PNG en headless). Depuis la racine du depot :

```sh
godot --headless --path Satsuki-Tools/StageMapGeometryTest --script test.gd
```
 Il n'est pas un test de compilation C# ni de l'export complet. Exigence avant reception : compiler avec Godot .NET du projet et generer le PNG reel dans l'editeur. Le TP SS-MVP-F.1 centralise egalement l'isolation du dock et de ses indicateurs. Voir [WorkspaceIsolation.md](WorkspaceIsolation.md) pour le fonctionnement et la recette de validation distincte.


## Socle commun de rendu — TP SS-MVP-F.2.1

La capture isolée est désormais déléguée à `StageCaptureService`. Le contrat cartographique v1 reste inchangé pour AQW et le Board Designer. Voir [StageCaptureService.md](StageCaptureService.md) pour l'audit, les limites et la nouvelle recette d'intégration .NET.

## Stage Map Generator — TP SS-MVP-F.2.2

Le bouton distinct **Stage Map Generator (floor / roof)** configure une référence Y
et l'exclusion sélective de meshes de toiture, avec aperçu et export cartographique
v2 provisoire. L'ancien bouton et le ZIP Board Designer restent au contrat v1.
Consulter [StageMapConfiguration.md](StageMapConfiguration.md) pour l'utilisation,
le contrat proposé, les limites et la recette de validation.
