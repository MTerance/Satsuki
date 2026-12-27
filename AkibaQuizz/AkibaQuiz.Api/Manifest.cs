using OrchardCore.Modules.Manifest;

[assembly: Module(
    Name = "AkibaQuizz",
    Author = "Akiba Quiz Show",
    Version = "0.4.0",
    Description =
        "Module métier Akiba Quiz Show : " +
        "administration du catalogue de questions et de quiz, " +
        "gestion des référentiels et des médias, " +
        "statistiques éditoriales, journal d'audit " +
        "et API REST d'intégration.",
    Category = "Akiba Quiz Show"
)]

// Orchard Core ignores the implicit module feature once explicit features exist.
// Keep the installed feature identifier and original metadata for all legacy components.
[assembly: Feature(
    Id = "AkibaQuiz.Api",
    Name = "AkibaQuizz",
    Description = "Module métier Akiba Quiz Show : administration du catalogue de questions et de quiz, gestion des référentiels et des médias, statistiques éditoriales, journal d'audit et API REST d'intégration.",
    Category = "Akiba Quiz Show"
)]

[assembly: Feature(
    Id = AkibaQuiz.Api.Accounts.AccountFeature.Id,
    Name = "AkibaQuizz — Comptes permanents",
    Description = "Socle des comptes permanents (REG-B.1). Ne publie aucune route d'inscription.",
    Category = "Akiba Quiz Show",
    Dependencies = ["AkibaQuiz.Api", "OrchardCore.Users", "OrchardCore.Roles"]
)]

[assembly: Feature(
    Id = AkibaQuiz.Api.Accounts.Registration.RegistrationFeature.Id,
    Name = "AkibaQuizz — Inscription permanente (recette)",
    Description = "Parcours REG-B.2. Fermé par défaut ; réservé à la qualification sur une instance isolée.",
    Category = "Akiba Quiz Show",
    Dependencies = ["AkibaQuiz.Accounts", "OrchardCore.Email"]
)]
