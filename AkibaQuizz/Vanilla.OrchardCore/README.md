# Akiba Quiz Show 2.1.0 — multipage
Orchard Core 3.0.1 / .NET 10. Identifiant Vanilla.OrchardCore conservé. Remplacer le projet existant, recompiler, sélectionner le thème. Aucun changement de base.

Le layout affiche la zone Content sans injection automatique de la page d’accueil. Créer les routes publiques via les contenus Orchard (Autoroute), ou via les contrôleurs du module métier. Pour la page d’accueil, définir un contenu comme homepage. Les shapes AkibaPage*.liquid sont des exemples à appeler depuis un template de contenu ou une vue via `{% shape "AkibaPageHome" %}`. Ne pas confondre ces shapes avec des routes automatiques. Pour les espaces privés, les modules doivent fournir routes, autorisation serveur et données; sélectionner explicitement les alternates Layout__Player / Layout__Organizer / Layout__Authentication depuis le code du module. Ne pas publier les maquettes privées comme pages anonymes. Login reste natif Orchard. Aucun formulaire fictif ne collecte de données.

Preview/index.html : aperçu autonome multipage, ouvrir dans un navigateur. Les liens y sont relatifs. Les pages privées sont des maquettes sans authentification ni données. Le logo typographique est provisoire; les deux illustrations sont reprises des fichiers originaux du projet. Les anciens assets Vanilla sont conservés mais non chargés par le nouveau layout. Aucun JS historique chargé.

Compilation et intégration Orchard non vérifiées dans cet environnement (SDK absent). Tester avec le projet hôte, notamment href, sélection des alternates, ressources et permissions.

## Catalogue des routes proposées
- / : La culture japonaise entre en jeu.
- /le-jeu : Le concept
- /modes : Modes de jeu
- /modes/arcade : Arcade
- /modes/sugoroku : Sugoroku
- /mascottes : Les mascottes
- /evenements : Événements
- /sessions : Sessions
- /classements : Classements
- /actualites : Actualités
- /galerie : Galerie
- /comment-jouer : Comment jouer
- /faq : FAQ
- /contact : Contact
- /mentions-legales : Mentions légales
- /player : Tableau de bord
- /player/profil : Profil
- /player/avatar : Avatar
- /player/inscriptions : Inscriptions
- /player/historique : Historique
- /player/statistiques : Statistiques
- /player/parametres : Paramètres
- /organizer : Tableau de bord
- /organizer/evenements : Événements
- /organizer/sessions : Sessions
- /organizer/calendrier : Calendrier
- /organizer/participants : Participants
- /organizer/game-masters : Game Masters
- /organizer/resultats : Résultats
- /organizer/statistiques : Statistiques
- /organizer/parametres : Paramètres
- /Login : Connexion