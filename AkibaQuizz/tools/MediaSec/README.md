# Maintenance Media locale — AkibaQuizz

La composition utilise le paquet NuGet privé **OrchardCore.Media 3.0.1.4**. Il est conservé dans le dépôt
sous `.media-sec3-feed/` afin de permettre une restauration sans serveur NuGet privé, sans Azure Blob et sans S3.
Ne jamais le publier sur NuGet.org. La licence BSD-3-Clause d'Orchard Core est conservée dans `CmsLocal` et dans les sources de l'overlay.

## Artefact immuable

- `Package-Provenance.json` : commit amont, empreintes SHA256 du nupkg qualifié et de sa DLL, dépendances, référence du rapport Windows.
- `Composition-RC3.json` : liste des modules et provenance de la composition qualifiée.
- `OrchardCore-3.0.1-RC4/` : overlay source exact qui a servi à la qualification MEDIA-SEC.2b RC4, scripts, empreintes et licence. Ne pas modifier cet instantané.
- `../../CmsLocal/` : liste des références et fichiers d'initialisation CMS de la composition locale.
- `Dockerfile.MediaSec3.candidate` : **préparation seulement**, pas un Dockerfile actif. MEDIA-SEC.4 décidera du Dockerfile final et du compose.

Le code Media est toujours le code Orchard 3.0.1 avec l'overlay NetVips RC4 ; seules ses références, son
identité de paquet et son numéro privé sont contrôlés localement. Les deux bundles CMS globaux et les modules
Media Azure/S3 ainsi que DataProtection.Azure ne sont pas inclus.

## Restauration et vérification

Depuis la racine du dépôt, après qualification 3b et sans démarrer le site :

```powershell
Get-FileHash .media-sec3-feed/OrchardCore.Media.3.0.1.4.nupkg -Algorithm SHA256
dotnet restore AkibaQuiz.slnx --configfile NuGet.Config -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low -warnaserror:NU1900,NU1901,NU1902,NU1903,NU1904,NU1905
```

Comparer le hash avec `Package-Provenance.json`. Le `NuGet.Config` dirige uniquement l'identifiant exact
`OrchardCore.Media` vers le feed local, les autres paquets et l'audit vers nuget.org. Le cache `.media-sec3-packages/`
est propre au dépôt et exclu de Git et de Docker. Une variable NUGET_PACKAGES ou un réglage MSBuild explicite
peut le surcharger : ne pas utiliser un ancien cache MEDIA-SEC.3a, et contrôler le nupkg restauré.
Ne pas versionner le cache. Versionner le paquet privé exact, les sources et la documentation.

## Reconstruction et mise à jour

1. Créer un dossier de travail indépendant, copier **entièrement** `OrchardCore-3.0.1-RC4/` à cet endroit.
2. Exécuter son `Test-MediaSec2b.ps1` selon son README, à partir du dépôt Orchard épinglé
   (commit b9c4b2f23e56ef11fbdbd28603c871d1b0fc9deb). Vérifier les 23 tests et l'audit complet.
3. Pour une nouvelle livraison, attribuer un **nouveau numéro privé** après validation de la stratégie de version :
   définir PackageVersion uniquement dans le csproj OrchardCore.Media, pas dans les autres projets Orchard.
   Conserver l'identité OrchardCore.Media, la licence BSD-3-Clause et les versions Orchard officielles.
   Exécuter une restauration avec `-p:VersionSuffix=` puis un pack Release avec le même paramètre et
   `-p:IncludeSymbols=false`, vers un feed temporaire. Ne pas utiliser un cache de restauration ancien.
4. Mettre à jour atomiquement les références exactes Web/API, le manifeste de provenance, le mapping et les
   contrôles de version/hash. Refaire intégralement MEDIA-SEC.2b et la qualification AQS, Windows ET Linux,
   ainsi que les tests fonctionnels du tenant. Contrôler nuspec, dépendances, découverte Orchard et DLL publiées.
5. Les builds d'un même numéro privé peuvent produire des octets différents : **ne jamais substituer un nupkg
   reconstruit au 3.0.1.4 qualifié**, même provenant du même commit. Le changement de SHA256 impose un nouveau
   lot de qualification, un nouveau numéro et une procédure de mise à jour. Pour reproduire la livraison
   actuelle, restaurer le fichier nupkg versionné et vérifier son empreinte.

Les avis NuGet évoluent : l'absence de diagnostic lors de la qualification de décembre 2026 n'est pas une
garantie générale. Refaire l'audit à chaque mise à jour et avant de publier.
La qualification 3b ne démarre pas de tenant, n'active/désactive aucune feature et ne modifie aucune base.
Les URL historiques signées, les profils Media, permissions, recette SMTP/inscriptions et chargement NetVips
sous Linux restent à vérifier avant mise en production. Voir le README RC4 pour les limites de compatibilité
des tokens historiques et les politiques de cache.
