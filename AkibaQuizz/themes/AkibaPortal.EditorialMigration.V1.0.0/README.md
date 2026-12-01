# Akiba Portal — Migration éditoriale V1.0.0

**Cible :** AkibaQuizz DEV, Orchard Core 3.0.1, thème Vanilla.OrchardCore V2.1.0. **Statut :** package candidat, validé statiquement, non exécuté sur une instance Orchard. Ne pas importer directement en production.

## Résultat

Une seule importation crée une composition ordonnée via BagPart (module Flows déjà actif). Les 15 pages sont converties : 35 blocs de premier niveau, 12 cartes contenues, 7 types de blocs proposés (titre, hero, panneau, grille, illustration, bouton, texte enrichi). Les deux contenus `Navigation principale` et `Navigation pied de page` contiennent les 12 liens de navigation existants. Les liens Joueur/Organisateur/Connexion, l'identité visuelle et le crédit TemplateMo restent dans le layout. Les deux JPEG originaux sont importés dans `akiba-portal/editorial-v1/` de la médiathèque.

Les identifiants de contenu, alias, routes, titres, propriétaires et création des 15 pages sont repris de l'export source. Des identifiants de version distincts sont prévus pour la migration. PageKey devient facultatif et sert seulement au fallback des pages non converties ; ne pas le modifier sur les pages existantes. Les nouvelles pages se composent avec les blocs, sans nouveau fichier Liquid. Le layout et le dispatcher sont fournis comme templates Orchard stockés dans le CMS (`Layout`, `Content__AkibaPage`), avec copies sources dans `theme/` pour suivi Git. Ne pas copier ces fichiers dans le thème en plus de l'importation. Les templates actifs du CMS ont vocation à remplacer les shapes correspondantes du thème ; la vérification effective fait partie de la recette de qualification.

Ce package ne touche pas les contrôleurs, les contrats REST, les comptes, les permissions, les paramètres du site, le thème actif, `Quizz.db`, les layouts privés ni les fonctionnalités métier. Actualités, événements, sessions, classements et contact conservent leur contenu de démonstration éditable ; aucune fausse donnée dynamique ni formulaire n'est ajouté. Les types autonomes Actualité/Mascotte et leur agrégation automatique ne sont pas inclus : cette version rend leurs pages modifiables immédiatement. Les liens gérés par les blocs sont des chemins internes commençant par `/` (sans espace, `:`, `\\`, `%`, ni `//` en début). Les liens externes peuvent être intégrés au bloc Texte enrichi via l'éditeur et sa sanitisation ; ne pas y écrire de Liquid.

## Installation unique (DEV)

1. Décompresser le ZIP extérieur dans un dossier distinct, par exemple `AkibaQuizz\migration-editoriale`. Ne pas importer ce ZIP extérieur. Fermer les éditeurs de contenus et suspendre les autres interventions CMS le temps de l'opération.
2. Dans Orchard, vérifier qu'il n'y a pas de brouillon ou modification non publiée sur les 15 pages. Exécuter de nouveau le plan `AkibaPortalReference` et enregistrer le package sous `deployments\AkibaPortal.BeforeEditorial.zip`. Les 15 versions doivent être celles de l'export fourni. Si l'inventaire a changé, ne pas forcer l'import : le package doit être reconstruit avec l'export récent. Vérifier également dans l'écran Templates que `Layout` et `Content__AkibaPage` n'ont pas de personnalisation à conserver (ils seront remplacés). Vérifier que les nouveaux noms techniques `AkibaHeading`, `AkibaHero`, `AkibaPanel`, `AkibaCardGrid`, `AkibaImage`, `AkibaButton`, `AkibaRichText`, `AkibaNavigationLink`, `AkibaPortalNavigation` n'existent pas déjà et que les chemins médias/alias de navigation ne sont pas utilisés. Cette migration est volontairement à usage unique ; ne pas la réimporter après avoir commencé l'édition.
3. Depuis la racine du dépôt, vérifier `docker compose ps`. Le script est volontairement limité à `akiba-quiz-dev-web`, au volume `akiba-quiz-dev_orchard-data` monté en `/app/App_Data`, avec `/app/QuizData` monté séparément en bind et `AKIBA_DB_PATH=/app/QuizData/Quizz.db`. L'image Alpine doit être disponible (`docker image inspect alpine:3.22` ; si absente, `docker pull alpine:3.22`). Vérifier que le site est en bonne santé avant de commencer. Les scripts ne nécessitent aucune clé API.
4. Exécuter depuis la racine du dépôt :

```powershell
.\migration-editoriale\Install-EditorialMigration.ps1 `
    -CurrentExport '.\deployments\AkibaPortal.BeforeEditorial.zip'
```

Le script vérifie les identités/versions, l'empreinte du ZIP interne et les montages, arrête le conteneur, archive intégralement le volume Orchard via un montage lecture seule, vérifie la lisibilité du tar puis redémarre le conteneur. Il ne fait pas l'import authentifié. Le dossier `backups\AkibaEditorialBefore-...` contient le tar, son empreinte et l'export préalable ; le conserver localement et le protéger (il contient les données CMS et potentiellement des secrets). Ne pas poursuivre si la sauvegarde échoue.

5. Lorsque le site est de nouveau accessible, ouvrir `http://localhost:8092/Admin`, **Tools → Deployments → Package Import**, sélectionner uniquement `migration-editoriale\deployments\AkibaPortal.Editorial.Import.zip`, cliquer sur Import. Les quatre étapes sont `ContentDefinition`, `media`, `content`, `Templates`. Aucun build Docker, reset Orchard ni accès SQL n'est nécessaire. En cas d'erreur, ne pas relancer l'import à l'aveugle : consulter le message et les logs, puis restaurer si nécessaire.

6. Vérifier le résultat avant de modifier les contenus :

```powershell
.\migration-editoriale\Test-EditorialMigration.ps1 `
    -BaseUrl 'http://localhost:8092' `
    -ReportPath '.\deployments\AkibaEditorial.Validation.json'
```

Le script contrôle les 15 routes, les H1, textes et liens initiaux, le marqueur du rendu éditorial, les menus dynamiques, les deux médias, la feuille CSS et les trois endpoints Health. Il est prévu pour Windows PowerShell 5.1/PowerShell 7, mais n'a pas été exécuté dans ces runtimes. Le script teste l'état initial (après modification volontaire des textes/liens, actualiser le référentiel). Un échec du marqueur ne prouve pas une perte de contenu : il peut signaler une priorité de template ou un problème Liquid. Les assertions sont volontairement strictes sur la fidélité à l'état initial. Si nécessaire, examiner les logs `docker compose logs --tail=100 web`.

7. Vérification manuelle indispensable : ouvrir un contenu **Page Akiba** depuis Manage Content (par ex. Les mascottes), contrôler les blocs dans l'éditeur, changer temporairement le texte d'une carte dans un brouillon, sauvegarder et vérifier que la page publique reste inchangée, utiliser Preview si disponible, publier et contrôler le rendu ; remettre le texte d'origine et publier. Vérifier de même qu'un champ Media sélectionne les fichiers et qu'une grille permet d'ajouter/réordonner des cartes. Tester l'ajout d'une nouvelle page brouillon sans PageKey, avec un titre et un bloc, puis la supprimer (ne pas publier un contenu de test sur une route utilisée). Vérifier également l'édition de Navigation principale et le back-office Quiz Studio/AkibaQuizz. Les intitulés de l'éditeur BagPart dépendent de la version et de la traduction : aucune capture UI n'est prétendue vérifiée. Le module Content Preview est actif dans l'export, mais son fonctionnement doit être contrôlé.

8. Après validation, créer un plan d'export complet distinct contenant les types `AkibaPage`, `AkibaPortalNavigation` et leurs types/parts imbriqués, les contenus des deux types, les Templates `Layout` et `Content__AkibaPage`, les médias du dossier `akiba-portal/editorial-v1` et les paramètres/feature/thème nécessaires déjà présents dans le plan initial. Exporter `AkibaPortal.Editorial.Full.zip`. Pour vérifier l'inventaire exporté avant toute édition volontaire :

```powershell
.\migration-editoriale\Test-EditorialMigration.ps1 `
    -AfterExport '.\deployments\AkibaPortal.Editorial.Full.zip'
```

L'option compare les identifiants, alias, routes, publication et nombre de blocs, ainsi que la présence des deux navigations. La Recipe de déploiement n'est pas une sauvegarde complète du CMS : conserver aussi le tar.

## Usage quotidien

Ouvrir **Manage Content**, filtrer les contenus **Page Akiba**, sélectionner une page, modifier les blocs (BagPart), puis enregistrer en brouillon ou publier. Pour créer une page, utiliser New → Page Akiba, saisir le titre, un alias unique et un chemin libre, laisser PageKey vide, ajouter les blocs. Pour gérer les menus, modifier les contenus **Navigation Akiba** (alias `akiba-editorial-nav-header` et `akiba-editorial-nav-footer`, à conserver) et publier. Ajouter/réordonner des liens locaux depuis leurs blocs. Les champs Media pointent sur des fichiers de la médiathèque ; ne pas supprimer un fichier encore utilisé. Conserver les classes CSS du thème ; les textes riches sont filtrés avec `sanitize_html` et le rendu Liquid éditorial désactivé pour ce champ. L'accès aux templates reste réservé aux administrateurs de confiance.

## Restauration

Si la migration échoue, interrompre les modifications CMS. Restaurer uniquement en DEV et uniquement si le retour à l'instant de sauvegarde (perte des modifications CMS ultérieures) est accepté. Ce script **remplace l'intégralité du volume App_Data**, pas uniquement les pages. Le script crée d'abord un second tar de l'état courant avant de vider le volume ciblé et d'y extraire la sauvegarde vérifiée. Il ne monte ni ne modifie `QuizData`. Le conteneur doit être démarré avant de lancer ce script ; en cas d'échec après vidage, il reste arrêté et il faut récupérer à partir de la sauvegarde avant de le redémarrer. Ne jamais utiliser `docker compose down -v`.

```powershell
.\migration-editoriale\Restore-EditorialMigration.ps1 `
    -BackupDirectory '.\backups\AkibaEditorialBefore-YYYYMMDD-HHMMSS' `
    -ConfirmRestore
```

Remplacer le chemin par celui affiché à l'installation. Recontrôler les 15 routes, l'administration et les endpoints Health après restauration. Les fichiers sources du thème n'ont pas été changés par l'import ; la restauration du volume supprime également les overrides Templates, médias et types ajoutés depuis le point de sauvegarde.

## Provenance et limites

Sources exactes : deux ZIP fournis ; voir `reference/source.sha256.txt`, `inventory.json` et `static-validation.txt`. Le modèle Recipe est construit à partir de la structure `ContentDefinition` réellement exportée. Références techniques :
- https://docs.orchardcore.net/en/3.0.1-temp/reference/modules/Flow/BagPart/
- https://docs.orchardcore.net/en/stable/reference/modules/Recipes/
- https://docs.orchardcore.net/en/stable/reference/modules/Templates/
- https://docs.orchardcore.net/en/stable/reference/modules/Media/
- https://docs.orchardcore.net/en/stable/reference/modules/Contents/
- https://docs.orchardcore.net/en/stable/reference/modules/Liquid/

La qualification statique n'est pas une validation du moteur Orchard. Aucun conteneur de l'utilisateur n'a été accédé depuis ChatGPT ; l'import, les éditeurs natifs, le rendu des templates et la sauvegarde/restauration nécessitent une qualification DEV. Les fonctionnalités de sécurité/permissions, SEO, articles et données métier restent distinctes. Les changements éditoriaux à venir sont gérés depuis Orchard ; la refonte du back-office des quiz demeure le chantier principal.
