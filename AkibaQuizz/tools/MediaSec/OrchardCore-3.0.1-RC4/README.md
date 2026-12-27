# AkibaQuizz — MEDIA-SEC.2b — Module Media local NetVips — RC4

## Correctif RC4 — deux dépendances transitives restantes

Le rapport Windows RC3 20261227-214716-263-3755df confirme : clone local et commit conformes, base et overlay vérifiés, restauration réussie. Les 18 diagnostics de sécurité correspondent exactement à trois avis répétés dans six projets : MySqlConnector 2.4.0 (GHSA-473q-m89c-ghf8, moyen) et System.Security.Cryptography.Pkcs 9.0.4 (GHSA-2fmv-rv2c-59x7, moyen ; GHSA-846f-f764-76mx, élevé). Aucun avis SourceLink de la RC2 n'est présent dans ce rapport.

RC4 ajoute deux `PackageVersion` dans le groupe central dédié aux correctifs transitifs (`CentralPackageTransitivePinningEnabled=true` déjà activé dans Orchard) : MySqlConnector **2.6.1**, version corrigée publiée par son mainteneur, et System.Security.Cryptography.Pkcs **10.0.13**, branche stable .NET 10 corrigée pour les deux avis Microsoft. Les deux versions sont vérifiées dans chaque cible des deux graphes qualifiés après restauration. Les dépendances RC3 (SourceLink 10.0.303 et System.IO.Hashing 10.0.11) restent inchangées. Aucun avertissement supprimé, aucun changement de configuration SQLite, aucun ajout de serveur MySQL. La possibilité d'exclure les fournisseurs SGBD inutilisés de la future composition privée sera étudiée séparément au lot 3 ; ce n'est pas nécessaire pour qualifier Media 2b.

- https://github.com/advisories/GHSA-473q-m89c-ghf8
- https://github.com/advisories/GHSA-2fmv-rv2c-59x7
- https://github.com/advisories/GHSA-846f-f764-76mx
- https://www.nuget.org/packages/MySqlConnector/2.6.1
- https://www.nuget.org/packages/System.Security.Cryptography.Pkcs/10.0.13

Exécuter depuis le dossier RC4 extrait, avec une destination `oc` inexistante :

```powershell
.\Test-MediaSec2b.ps1 -CloneFromVerifiedCheckout 'F:\Assets\AkibaQuizz-MEDIA-SEC2b-1.0.0-rc3\oc'
```

La copie RC3 reste intacte ; le script repart du commit Orchard épinglé, pas des fichiers modifiés par l'overlay. Le moteur, le middleware et les 23 essais sont inchangés (version du rapport uniquement). Les tests de compatibilité NuGet, la compilation et les 23 essais restent à exécuter sur Windows ; aucun SDK .NET ni PowerShell disponible dans l'environnement de préparation. Un avis supplémentaire ou un échec de restauration reste bloquant.

## Historique RC3 — audit NuGet

La RC2 a dépassé le contrôle de provenance LF/CRLF et a atteint la restauration NuGet. L'avis GHSA-23fw-v26w-5fgq (CVE-2026-62900) signale Microsoft.Build.Tasks.Git 10.0.300. Le fichier central Orchard référence Microsoft.SourceLink.GitHub 10.0.300 ; la version 10.0.303 est publiée avec une dépendance Microsoft.Build.Tasks.Git >= 10.0.303 (version corrective indiquée dans l'avis) et System.IO.Hashing >= 10.0.11. Le fichier central est donc mis à jour vers Microsoft.SourceLink.GitHub 10.0.303 et System.IO.Hashing 10.0.11, pour éviter un conflit de version. Références :

- https://github.com/advisories/GHSA-23fw-v26w-5fgq
- https://www.nuget.org/packages/Microsoft.SourceLink.GitHub/10.0.303
- https://www.nuget.org/packages/System.IO.Hashing/10.0.11

L'audit complet reste bloquant ; les diagnostics NU1900–NU1905 sont désormais consignés dans AuditDiagnostics du rapport, même si la restauration échoue. La qualification ne prouve pas l'absence de vulnérabilités inconnues. Le SDK .NET 10 installé doit également être à jour (Microsoft recommande une version corrigée, dont 10.0.303 pour cette branche). À cette étape RC3, aucun autre package n'était modifié ; le moteur et les 23 essais sont inchangés (version du rapport uniquement).

**Sans télécharger à nouveau Orchard Core :** la copie RC1 a déjà été modifiée par la RC2, donc ne pas la réutiliser directement. Depuis la RC3 décompressée, créer une nouvelle copie indépendante à partir des objets Git de l'ancien checkout :

```powershell
.\Test-MediaSec2b.ps1 -CloneFromVerifiedCheckout 'F:\Assets\AkibaQuizz-MEDIA-SEC2b-1.0.0-rc1\oc'
```

La destination par défaut est `oc` dans le dossier RC3 et doit être inexistante. Le clone local ne récupère pas l'overlay déjà appliqué, ni les fichiers ignorés, ni les sorties de build ; les objets sont copiés sans hardlinks. L'ancien checkout n'est ni réinitialisé ni modifié. Origine et commit source sont contrôlés, puis l'intégralité des contrôles de provenance RC2 est exécutée sur le nouveau checkout. À défaut, utiliser un nouveau clone distant. L'option `-ReuseVerifiedCheckout -CheckoutRoot ...` reste réservée à une copie vierge. Le contrôle RC2 accepte uniquement la différence LF/CRLF vérifiée par empreinte normalisée ; aucune autre divergence n'est autorisée.

## Référence et périmètre

Après MEDIA-SEC.2a RC2 (41/41 essais natifs Windows, NetVips 3.2.0 / NetVips.Native 8.18.8), voici une **première adaptation de sources du module OrchardCore.Media**, sur le tag public v3.0.1. L'utilisateur a confirmé l'absence de besoin Azure Blob Storage et Amazon S3. Ce lot ne modifie pas AkibaQuizz, ne produit pas de packages NuGet destinés au site et ne déploie pas de service. Le checkout Orchard est un espace isolé dédié à la future variante privée.

Le script clone en lecture seule le tag Orchard public dans un nouveau dossier `oc` (hors dépôt AkibaQuizz), vérifie 24 blobs de base et leurs SHA256, puis applique l'overlay vérifié et supprime cinq anciens composants ImageSharp de ce module. Les sources qualifiées du moteur, de ses contrats et de son garde de limites sont conservées exactement, sans dupliquer les enums publics 3.0.1. La notice BSD de source Orchard est incluse et devra être conservée. Le moteur, les versions et les limites expérimentales de 2a sont réutilisés.

## Exécuter sur Windows

Extraire cette archive dans F:\Assets, hors du dépôt AkibaQuizz. Il faut Git, PowerShell 7, .NET SDK 10 compatible avec le global.json Orchard (10.0.200 ou ultérieur selon roll-forward), accès GitHub public et NuGet.org et suffisamment d'espace pour restaurer les sources Orchard.

```powershell
.\Test-MediaSec2b.ps1
```

Par défaut, le script ne réutilise ni n'écrase de checkout existant ; seule l'option explicite `-ReuseVerifiedCheckout` autorise la reprise d'une copie vierge vérifiée. Si le dossier `oc` existe, on peut choisir un autre chemin **inexistant** et court, hors du projet :

```powershell
.\Test-MediaSec2b.ps1 -CheckoutRoot 'F:\Assets\oc-sec2b-recette'
```

Conserver ce checkout après qualification, car il constitue la base du chantier 3. Ne rien pousser sur GitHub et ne pas copier ses DLL dans le web réel.

Le build restaure le module Media et le projet console de qualification ciblé, pas toute la solution Orchard. Le script contrôle leurs graphes NuGet résolus, détecte les familles interdites ImageSharp/Azure Blob/S3, exige les versions NetVips retenues, conserve l'audit NuGet (arrêt si avis NU1900–NU1905 ou erreur) et inspecte la sortie DLL. La compilation utilise les réglages Orchard d'origine, y compris les analyseurs : aucune suppression des avertissements. Le banc console référence le véritable module Media modifié, avec 23 essais synthétiques. Le SDK et PowerShell ne sont pas disponibles ici ; la qualification est donc à exécuter sur votre Windows.

Retourner le JSON `reports/MEDIA-SEC2b-Qualification-*.json`. En cas de KO transmettre également le log Clone, CloneLocal, Restore, Build ou Run correspondant à FailureStage (Restore pour Audit NuGet). Ne pas relancer au même checkout après un KO : conserver ce dernier pour analyse ou choisir un nouveau chemin.

## Changements et décisions de qualification

- Les contrats IMediaFileStore, IMediaFileProvider, IMediaTokenService (signature publique des méthodes) et enums Core sont conservés. Les anciens types propres au middleware SixLabors sont supprimés. Le constructeur de MediaTokenService change pour ne plus référencer IImageWebProcessor. Le nom historique interne ImageSharpUrlFormatter est conservé sur 3.0.1 : il ne dépend pas de SixLabors et conserve les générateurs d'URL, tags et profils.
- Le tag 3.0.1 utilise un HMAC historique concaténant les valeurs de commandes. Pour éviter l'ambiguïté entre nom et valeur et les comparaisons insensibles à la casse, le nouveau token est v2 : HMAC-SHA256 sur représentation JSON canonique nom/valeur et séparation de domaine; comparaison FixedTimeEquals. Même clé de tenant existante, sans migration ni remplacement de clé. Le token n'est pas une autorisation de lecture. Les anciens tokens sont rétrogradés au régime **non signé** : tailles publiques SupportedSizes et pas de point focal/couleur avancés. Les anciens liens signés demandant une taille hors liste peuvent donc afficher l'original à la place du redimensionnement. Régénérer les URLs des profils après intégration. Si clé absente/courte, il n'y a pas de mode privilégié. Un token v2 invalide laisse la requête au pipeline statique original autorisé. Aucun token n'est stocké dans un cache mémoire à durée illimitée.
- Middleware local après SecureMediaMiddleware et avant UseStaticFiles. GET/HEAD uniquement; chemins ambigus, segments de traversée, séparateurs alternatifs, % résiduel, reparse points et provider non physique exclus des transformations. Le flux de source est limité et relu avant accès au cache, y compris sur hit. La résolution des fichiers reste IMediaFileProvider.
- Le cache dérivé se situe dans le dossier du tenant (App_Data/Sites/nom du tenant/aqs-resize-cache-v2 pour la configuration usuelle), hors Media et webroot. Aucune URL de cache. La clé SHA256 associe chemin, contenu source, commandes typées, version du moteur. Écriture par fichier temporaire et renommage, quota expérimental par instance/tenant 512 variantes et 128 Mio de variantes ; nettoyage ciblé et non récursif; ne pas suivre les reparse points. Aucun original n'est supprimé. L'ancien is-cache n'est ni lu ni purgé. Il devra être mis hors accès direct de manière contrôlée lors de la recette, car d'anciens fichiers peuvent exister sous webroot. Le cache FFmpeg AQS reste indépendant.
- Réponses dérivées conservatrices no-store et nosniff pour tous les accès, même publics. Pas de cache navigateur partagé ni HEAD corps. Cette décision est provisoire pour la recette ; le cache serveur privé fournit la réutilisation. Les requêtes conditionnelles et Range ne sont pas implémentées à ce stade. Le middleware statique existant continue de gérer les originaux. Les formats animés multipages/BMP/TGA/SVG, les cas invalides et les sources dépassant les limites restent non transformés (fallback original autorisé). En cas de saturation de deux traitements admis par tenant, 503 Retry-After 1. Pas d'interruption forcée d'un traitement natif déjà en cours. Les tailles, comportements avancés et quotas doivent être validés en recette.
- Le background task de nettoyage dérivé est adapté. L'ancien écran de purge du cache de stockage distant n'est pas encore retiré/modifié : décision au lot 3 de composition locale et recette. Les modules cloud ne sont pas ciblés par le build, ils existent toujours dans l'arbre upstream jusqu'à la recomposition du CMS du lot 3. Aucun package CMS ni DLL du web réel n'est modifié aujourd'hui.

## Essais 2b (23)

Origine sans commandes / GET + MIME + dimensions / hit cache / aucun fichier dans webroot ou Media / HEAD / POST / version seule / limites non signées / signature v2 / altération token / ancien token restreint / double paramètre / liaison nom-valeur HMAC / chemin ambigu / autorisation refusée même si cache existe / autorisation accordée / chevauchement racines cache-webroot-Media interdit / deux tenants / remplacement source / source supprimée / limite concurrence / format WebP / purge sans suppression d'originaux.

Les tests utilisent SecureMediaMiddleware réel avec IAuthorizationService simulé, pas la politique dynamique réelle et sa base Orchard. Ils inspectent l'assemblage modifié mais n'activent pas une feature ni un tenant. Le quota n'est pas une garantie multi-processus, les répertoires d'application demeurent des chemins administratifs de confiance, les contrôles ne constituent pas une sandbox native. La validation des permissions réelles, de tous les profils, des URLs existantes, des liens/symlinks, du cache sous charge, des codecs et des dépendances natives restera obligatoire avant exposition Internet.

## Suite

1. **MEDIA-SEC.2b qualifié** uniquement si build et 23 essais réussissent sans packages interdits dans les graphes ciblés.
2. **MEDIA-SEC.3** : fermeture de dépendances complète, composition CMS sans cloud et ImageSharp, packages privés avec versions distinctes, restauration AkibaQuiz.Api/Web/Web.Tests, adaptation du build Docker (aucun package officiel republié à l'identique).
3. **MEDIA-SEC.4** : test sur vrai Linux/Docker, inspection deps.json et fichiers publiés, audit global.
4. **MEDIA-SEC.5** : qualification tenant de recette, permissions/Media/jeux, non-régression REG-B2 (138 tests) et vérification données originales. Ne pas activer les inscriptions en production avant clôture.

## Références

- https://github.com/OrchardCMS/OrchardCore/tree/v3.0.1
- https://github.com/OrchardCMS/OrchardCore/pull/19369
- https://github.com/OrchardCMS/OrchardCore/tree/main/src/OrchardCore.Modules/OrchardCore.Media.NetVips
- https://learn.microsoft.com/aspnet/core/fundamentals/static-files?view=aspnetcore-10.0
- https://learn.microsoft.com/dotnet/api/system.security.cryptography.cryptographicoperations.fixedtimeequals

Base-Provenance.json identifie les blobs vérifiés de v3.0.1, Engine-Upstream-Provenance.json la source du moteur éprouvé dans 2a (enums déjà présents dans Core stable). Overlay-Provenance.json fixe les octets appliqués. La future version privée sera nommée distinctement au lot 3.
