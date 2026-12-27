# TP SS-MVP-F.2.2 — Stage Map Generator

## Périmètre

Ce TP ajoute une commande distincte dans la section du stage : **Stage Map Generator (floor / roof)**.
L'ancien bouton **Export Stage (JSON + PNG)** et l'export ZIP du Board Designer continuent à produire le contrat cartographique v1 inchangé. Le nouveau bouton produit un brouillon cartographique v2
en attendant la validation du contrat final et de l'import AQW (F.2.5–F.2.6). Attention : le numéro du
contrat stage-surfaces v2 existant est indépendant de celui de stage-map v2.

## Utilisation

1. Compiler Satsuki avec le SDK .NET 8 et Godot .NET correspondant au projet.
2. Ouvrir la scène dédiée Decor Manager et charger un stage enregistré, par exemple TestIceScream.
3. Cliquer **Stage Map Generator (floor / roof)**. La fenêtre indique l'intervalle Y des
   maillages visibles et liste les chemins exacts relatifs à la racine du stage. Les meshes
   les plus hauts sont affichés en premier, avec leur intervalle Y en coordonnées monde.
4. Saisir la hauteur réelle du sol de référence **Y** (signe et décimales acceptés). Le minimum
   des AABB n'est jamais utilisé automatiquement comme sol. Godot est Y-up ; X/Z décrivent
   le plan. La référence est une hauteur uniforme, pas une carte d'altitude ou un algorithme
   de détection du sol. Une valeur hors des bornes visibles déclenche un avertissement.
5. Pour masquer un toit, rechercher son chemin (nom ou chemin d'un mesh importé), puis cocher
   chaque mesh de toiture ou plafond à exclure. La recherche ne perd pas les sélections.
   « Clear exclusions » restaure le rendu complet ; « Reload source list » relit la scène sauvegardée.
6. Cliquer **Preview map** pour rendre une image PNG dans la fenêtre. Modifier la sélection
   invalide l'aperçu. Examiner le résultat avant d'exporter.
7. Cliquer **Save settings** si la configuration doit être retrouvée lors d'un prochain chargement
   du même stage. Les réglages sont conservés par UID de scène, localement sous
   `user://stage-map-settings/<uid>.json`. Aucune migration SQLite ni modification de la scène.
8. Cliquer **Export configured map (v2 draft)** et choisir le dossier parent. Une nouvelle
   capture est effectuée à partir des paramètres sélectionnés et de la scène sauvegardée,
   indépendante de l'aperçu. Deux fichiers sont créés dans un dossier unique : `stage.json`
   et `stage.png`. L'export n'enregistre pas automatiquement les réglages locaux.

L'ouverture fonctionne uniquement dans le contexte de travail dédié. Fermer la fenêtre
n'altère ni le stage ni les réglages déjà sauvegardés. Si un rendu est déjà lancé, il peut
se terminer dans son SubViewport isolé ; la fermeture annule seulement un dialogue de
destination encore ouvert et empêche l'affichage du résultat dans une fenêtre fermée.
En cas de changement du catalogue ou de renommage des meshes importés, les chemins obsolètes
sont refusés et doivent être resélectionnés explicitement. Les groupes SSS, meshes invisibles
et contenus d'autres viewports ne figurent pas dans la liste.

## Référentiel spatial

Le rendu et l'inspection parcourent la **même scène enregistrée** avec les mêmes règles.
Chaque exclusion porte sur un mesh précis (pas sur le sous-arbre entier). Les autres meshes,
y compris les enfants d'un mesh exclu, restent visibles s'ils respectent les règles habituelles.

Le cadrage est calculé sur l'ensemble de la géométrie visible de la source **avant** exclusion.
Un toit plus large que le sol n'entraîne donc pas un recadrage lorsqu'il est masqué.
Les coordonnées X/Z d'un pixel, la marge et la résolution du plan sont conservées.
Les bornes originales et celles de la géométrie rendue restent distinctes.

## Extrait du nouveau manifeste (proposé, non importable par un consommateur strict v1)

```json
{
  "schemaVersion": 2,
  "map": {
    "floor": {
      "mode": "uniform",
      "referenceY": -2.0
    },
    "capture": {
      "mode": "selectiveExclusion",
      "excludedMeshPaths": ["Structure/Roof"],
      "renderedGeometryHeightRange": { "minY": -3.0, "maxY": -2.0 }
    }
  }
}
```

Le document complet contient toutes les propriétés v1, dont les bornes X/Z, l'UID, le hash
du PNG, la projection et les axes. `map.geometryHeightRange` reste l'intervalle du stage
source avant filtrage ; `map.capture.renderedGeometryHeightRange` donne l'intervalle après
filtrage. La révision SHA-256 inclut les nouveaux réglages et le hash du PNG.
Le schéma complet est `stage-map.v2.schema.json`.

La coupe horizontale est désormais disponible (F.2.2c). Cocher **Height clipping (hide above Y)**, saisir une altitude absolue Y strictement supérieure au sol et au minimum de la géométrie, puis cliquer **Preview map**. Le plan proche de la caméra orthographique devient `max(0.05, cameraY - maxVisibleY)`. La taille et les coordonnées X/Z ne changent pas. Les exclusions manuelles restent facultatives et combinables. La coupe n'est appliquée qu'au rendu, ne modifie aucun mesh et ne crée pas de faces de coupe. Les éléments hauts utiles peuvent aussi être coupés. La mosaïque reste hors périmètre.

Le manifeste v2 ajoute `map.capture.maxVisibleY` seulement en mode `horizontalSection` ou `horizontalSectionWithExclusions`. `renderedGeometryHeightRange` reste l'intervalle des AABB des meshes retenus avant clipping, pas une mesure des pixels visibles. Les modes historiques et l'export v1 restent inchangés. Les anciens réglages sans champ de coupe restent lisibles. Vérifier la compatibilité des nouveaux modes avec AQW avant import.
L'éclairage neutre du moteur F.2.1 reste inchangé. L'altitude est une donnée cartographique,
elle n'ajoute pas encore un plane ou un indicateur dans la scène d'édition.

## Recette fonctionnelle

| ID | Action | Résultat attendu |
|---|---|---|
| MAP-01 | Compiler Satsuki et ouvrir le dock. | Bouton Stage Map Generator présent avec l'ancien bouton v1. |
| MAP-02 | Ouvrir sans stage, puis avec un stage. | Bouton désactivé sans stage ; actif avec un stage enregistré. |
| MAP-03 | Charger TestIceScream et saisir Y réel (positif, zéro, négatif). | Valeur saisie ; aucun choix implicite du Y minimum. Texte invalide ou non fini refusé. |
| MAP-04 | Filtrer les chemins et cocher plusieurs meshes. | Sélection conservée après changement de recherche ; plage Y visible. |
| MAP-05 | Prévisualiser avec puis sans les toitures séparables. | Toiture masquée uniquement dans la capture, sol et murs conservés. |
| MAP-06 | Comparer les deux plans avec même source. | Même résolution, orientation et bornes X/Z. |
| MAP-07 | Exporter v2 configuré. | stage.json + stage.png, référence Y et exclusions exactes, hash PNG valide. |
| MAP-08 | Cliquer Clear exclusions puis refaire l'aperçu. | Toiture visible ; mode standard lors de l'export. |
| MAP-09 | Exclure tous les meshes ou renommer un mesh précédemment sélectionné. | Refus explicite ; aucun export partiel. |
| MAP-10 | Save settings, fermer, rouvrir, changer de stage puis revenir. | Configuration retrouvée uniquement pour l'UID du stage sauvegardé. |
| MAP-11 | Changer d'onglet / fermer le contexte. | Nouvelle fenêtre verrouillée ou fermée ; pas de modification de la scène. |
| MAP-12 | Utiliser l'ancien export indépendant et le ZIP Board Designer. | Contrat carte v1 strict préservé ; workflow existant inchangé. |
| MAP-13 | Réception Lobby, Arcade et anciennes données SQLite. | Aucune régression. |

Depuis la racine du dépôt, après import Godot .NET du projet de test :

```powershell
dotnet build Satsuki/Satsuki.csproj
dotnet build Satsuki-Tools/StageCaptureServiceTest/StageCaptureServiceTest.csproj
```

Lancer F5 dans le projet de test `Satsuki-Tools/StageCaptureServiceTest/project.godot`
avec un moteur graphique (pas --headless). Il comporte désormais un second décor de test :
un sol rouge à altitude négative et un toit bleu plus large. Le test vérifie l'image réelle,
la disparition du toit, l'identité des bornes X/Z avant/après, la sauvegarde isolée des
réglages et le rejet des exclusions invalides.

Pour un export configuré :

```powershell
.\Satsuki\Documentation\StageMapExport\Test-StageMapExportV2.ps1 -ExportFolder "C:\Exports\TestIceScream-..."
```

## Vérifications réalisées

- Godot standard 4.8 : les cinq tests natifs de projection et le test d'isolation existant passent.
- Le nouveau décor de test se charge et les chemins, transformations, plages de hauteur négative
  et dimensions distinctes du toit et du sol ont été contrôlés dans Godot standard.
- Les schémas JSON v1/v2 sont valides ; contrôle d'un manifeste v1 réel, d'un exemple v2
  et du rejet d'exclusions incohérentes par le schéma.
- La compilation du nouveau code, le rendu C# réel et la recette de l'interface restent à
  exécuter dans Godot .NET ; le SDK .NET n'est pas disponible dans l'environnement de travail.
  La recette F.2.1 n'est pas réputée entièrement passée du seul fait du démarrage de F.2.2.

## Recette complémentaire F.2.2c

- Charger TestIceScream, saisir le Y réel du sol, activer la coupe sans sélectionner de mesh. Tester plusieurs altitudes au-dessus du sol et prévisualiser.
- Désactiver la coupe : vérifier le retour du toit. Activer de nouveau avec exclusions manuelles : vérifier leur cumul.
- Comparer les dimensions et bornes X/Z des exports avant et après coupe ; contrôler `maxVisibleY` et SHA-256 via le script v2.
- Sauvegarder puis rouvrir ; vérifier la conservation du réglage. Tester altitude égale ou inférieure au sol, NaN, texte vide, altitude négative valide.
- Vérifier le décor source, les autres onglets, l'ancien export v1 et le ZIP Board Designer.
- Lancer le test graphique `StageCaptureServiceTest` sous Godot .NET (pas headless).
