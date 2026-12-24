# TP SS-MVP-F.2.1 — Socle commun de capture du stage

## Audit de l'existant

- `StageMapExporter.ExportAsync(Node, string, string)` réalisait à la fois le chargement de la scène, l'extraction des meshes, le cadrage orthographique, le rendu et l'écriture du package v1.
- `StageInfoContainer` utilise cette API pour son export indépendant. `GameSurfaceExporter` (Board Designer) l'utilise également, puis lit le manifeste v1 pour produire son ZIP avec `stage-surfaces.json`. Ce contrat de surfaces reste distinct du futur contrat carte + illustrations.
- `SceneManager` possède une racine de preview identifiée par la métadonnée `satsuki_decor_manager_preview`. Une capture ne doit pas dépendre du nom de la racine ni masquer des nœuds de l'éditeur.

## Architecture réalisée

| Composant | Responsabilité |
| --- | --- |
| `StageCaptureService` | Charger le PackedScene sauvegardé, extraire la géométrie statique et les bornes, créer un monde 3D indépendant, configurer la caméra demandée, rendre puis encoder le PNG et libérer les ressources. Aucun accès aux profils SQLite ni aux fichiers de sortie. |
| `StageCaptureBounds` | Bornes 3D des maillages retenus au moment de la capture. Ce n'est pas la hauteur du sol. |
| `IStageCaptureView` | Stratégie de cadrage : dimensions de l'image et configuration d'une nouvelle Camera3D dans le SubViewport. |
| `StageCaptureResult<TView>` | Résultat contenant les paramètres de cadrage, les bornes et les octets PNG. |
| `StageMapExporter` / `MapCaptureView` | Cadrage orthographique v1, calcul des bornes cartographiques, manifeste, hash et package JSON + PNG. L'API publique est conservée. |

Le pipeline fonctionne depuis le thread principal Godot : scène source instanciée hors arbre, copie des meshes autorisés seulement dans un SubViewport avec son propre World3D, deux signaux FramePostDraw, lecture du PNG, nettoyage en finally. Les scripts de la scène source ne sont pas insérés dans l'arbre de capture ; ils ne reçoivent donc pas _EnterTree / _Ready dans ce monde. Aucun gizmo, caméra de navigation, plan de travail ni rectangle de joueur du workspace n'est copié. La scène de travail elle-même est refusée ; un sous-arbre marqué par la métadonnée du preview est également exclu, même si ce sous-arbre a été enregistré accidentellement dans un autre décor.

La projection n'est plus imposée par le moteur : le test d'intégration utilise aussi une caméra perspective. Ce n'est pas encore le module de photographie opérationnel.

## Compatibilité et limites

- Pas de changement de signature de `StageMapExporter.ExportAsync`, ni de version du manifeste, de SHA-256, d'orientation (+X, +Z), de marge, de résolution cartographique (2048 px grand côté), ni de procédure d'export ZIP du Board Designer.
- Pas de changement du schéma SQLite, du profil de surfaces, de l'interface actuelle ni des assets existants.
- La copie de géométrie et l'éclairage neutre du MVP d'origine restent identiques pour les scènes ordinaires. Le rejet explicite d'un sous-arbre portant la métadonnée SSS est la seule exclusion nouvelle. Des marqueurs anciens non identifiés qui auraient été enregistrés directement dans un asset devront être nettoyés manuellement ; ne pas filtrer arbitrairement par le nom.
- Géométrie statique visible MeshInstance3D / MultiMeshInstance3D uniquement ; aucune copie de CSG non converti, de sprites, de scènes dynamiques ou de contenus de SubViewport. L'éclairage du décor, les réglages photographiques, la galerie et la persistance seront ajoutés aux étapes suivantes. La sélection des toitures / découpe et la hauteur du sol relèvent de l'étape F.2.2, distincte de ce refactoring. Le service accepte des tailles de 2 à 4096 px par côté ; le map exporter conserve son propre cadrage.
- Le contrat AQW demeure proposé v1. Aucun import AQW ni changement de statut de publication ici.
- Le nom « F2 » déjà employé par le paquet de surfaces du Board Designer ne désigne pas le même chantier que les étapes de capture.

## Recette

### Automatisée

Depuis la racine du dépôt, exécuter les deux tests de projection et d'isolation déjà présents :

```sh
godot --headless --path Satsuki-Tools/StageMapGeometryTest --script test.gd
godot --headless --path Satsuki-Tools/DecorManagerIsolationTest --script test.gd
```

Le projet `Satsuki-Tools/StageCaptureServiceTest` compile directement les classes de production au lieu de dupliquer leur code. Il vérifie une vue en perspective, l'exclusion des previews identifiés / nœuds invisibles / sous-mondes, l'image réelle, l'export v1, sa somme de contrôle et le nettoyage du SubViewport, y compris les refus de paramètres invalides.

Avec Godot **.NET 4.7 correspondant au SDK du projet**, .NET SDK 8 et une session graphique, depuis le dépôt :

1. Ouvrir `Satsuki-Tools/StageCaptureServiceTest/project.godot` dans Godot .NET pour importer les ressources.
2. Exécuter `dotnet build Satsuki-Tools/StageCaptureServiceTest/StageCaptureServiceTest.csproj` depuis la racine du dépôt (configuration Debug).
3. Lancer le projet de test avec F5 (scène principale `CaptureTest.tscn`), ou via `godot --path Satsuki-Tools/StageCaptureServiceTest` (remplacer godot par le binaire .NET). Ne pas utiliser --headless : ce test attend le rendu et relit les pixels du PNG.
4. Attendre les trois lignes PASS et un code de sortie 0. Le dossier temporaire créé uniquement par le test est supprimé à la fin.

### Dans le vrai plugin

1. Compiler `Satsuki/Satsuki.csproj` avec le SDK correspondant.
2. Ouvrir Satsuki dans Godot .NET, charger StageTEST, exporter le plan ; comparer avec l'export avant refactoring, valider le PNG et lancer `Test-StageMapExport.ps1`.
3. Ajouter plusieurs indicateurs du SSS, exporter de nouveau ; vérifier l'absence de plans et de gizmos. Vérifier également l'export ZIP des surfaces et son manifeste, puis un aller-retour entre onglets et la persistance du profil Lobby/Arcade.
4. Tester une scène enregistrée avec un décor asymétrique et des transformations non nulles. Vérifier le cadrage, l'orientation et l'intégrité de l'export.
5. Effectuer la recette Windows puis Linux.

### Vérifications effectuées dans l'environnement de travail

Les deux tests Godot standard existants (cinq cas de projection et un test d'isolation natif) ont passé sous Godot 4.8 standard ; la nouvelle scène de test a aussi été chargée et ses bornes et métadonnées contrôlées dans ce moteur. L'environnement ne dispose pas de Godot .NET et du SDK .NET : la compilation C# et la recette de rendu intégrée de production restent à exécuter. Ne pas considérer le TP fonctionnellement réceptionné avant ces vérifications.
