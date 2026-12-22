using System;
using System.Threading.Tasks;
using AkibaQuiz.Api.Security;
using Microsoft.Extensions.Localization;
using OrchardCore.Navigation;

namespace AkibaQuiz.Api.Navigation
{
    public sealed class QuizStudioAdminMenu
        : INavigationProvider
    {
        private readonly
            IStringLocalizer<QuizStudioAdminMenu> _localizer;

        public QuizStudioAdminMenu(
            IStringLocalizer<QuizStudioAdminMenu> localizer)
        {
            _localizer = localizer;
        }

        public ValueTask BuildNavigationAsync(
            string name,
            NavigationBuilder builder)
        {
            if (!string.Equals(
                    name,
                    "admin",
                    StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.CompletedTask;
            }

            builder.Add(
                _localizer["AkibaQuizz"],
                "5",
                menu =>
                {
                    // ==================================
                    // 1. DASHBOARD
                    // ==================================

                    menu.Add(
                        _localizer["Dashboard"],
                        "1",
                        item => item
                            .Action(
                                "Index",
                                "QuizDashboard",
                                new
                                {
                                    area = "AkibaQuiz.Api"
                                })
                            .Permission(
                                QuizPermissions.ViewQuizCatalog));

                    // ==================================
                    // 2. BANQUE DE QUESTIONS
                    // ==================================

                    menu.Add(
                        _localizer["Banque de questions"],
                        "2",
                        item => item
                            .Action(
                                "Index",
                                "QuestionBank",
                                new
                                {
                                    area = "AkibaQuiz.Api"
                                })
                            .Permission(
                                QuizPermissions.ViewQuizCatalog));

                    // ==================================
                    // 3. CATALOGUE DES QUIZ
                    // ==================================

                    menu.Add(
                        _localizer["Catalogue des quiz"],
                        "3",
                        item => item
                            .Action(
                                "Index",
                                "GameCatalog",
                                new
                                {
                                    area = "AkibaQuiz.Api"
                                })
                            .Permission(
                                QuizPermissions.ViewQuizCatalog));

                    menu.Add(
                        _localizer["Catalogue des épreuves"],
                        "3.5",
                        item => item
                            .Action("Index", "ChallengeCatalog", new { area = "AkibaQuiz.Api" })
                            .Permission(QuizPermissions.ViewQuizCatalog));

                    menu.Add(
                        _localizer["Catalogue des décors"],
                        "3.6",
                        item => item
                            .Action("Index", "StageCatalog", new { area = "AkibaQuiz.Api" })
                            .Permission(QuizPermissions.ViewQuizCatalog));

                    // ==================================
                    menu.Add(
                        _localizer["Plateaux"],
                        "3.7",
                        item => item
                            .Action("Index", "BoardLayoutCatalog", new { area = "AkibaQuiz.Api" })
                            .Permission(QuizPermissions.ViewQuizCatalog));

                    menu.Add(
                        _localizer["Game Studio — Rush / Quest"],
                        "3.8",
                        item => item
                            .Action("Index", "BoardGameplayCatalog", new { area = "AkibaQuiz.Api" })
                            .Permission(QuizPermissions.ManageQuizGames));

                    menu.Add(
                        _localizer["Mécaniques de plateau"],
                        "3.9",
                        item => item
                            .Action("Index", "BoardMechanicCatalog", new { area = "AkibaQuiz.Api" })
                            .Permission(QuizPermissions.ManageQuizGames));

                    menu.Add(
                        _localizer["Règles de plateau"],
                        "3.95",
                        item => item
                            .Action("Index", "BoardRuleCatalog", new { area = "AkibaQuiz.Api" })
                            .Permission(QuizPermissions.ManageQuizGames));

                    menu.Add(
                        _localizer["Publications des jeux"],
                        "3.97",
                        item => item.Action("Index", "GamePublicationCatalog", new { area = "AkibaQuiz.Api" })
                            .Permission(QuizPermissions.ManageQuizGames));

                    // 4. CATEGORIES ET TAGS
                    // ==================================

                    menu.Add(
                        _localizer["Catégories et tags"],
                        "4",
                        item => item
                            .Action(
                                "Index",
                                "QuizReferences",
                                new
                                {
                                    area = "AkibaQuiz.Api"
                                })
                            .Permission(
                                QuizPermissions.ManageQuizReferences));

                    // ==================================
                    // 5. JOURNAL D'AUDIT
                    // ==================================

                    menu.Add(
                        _localizer["Journal d'audit"],
                        "5",
                        item => item
                            .Action(
                                "Index",
                                "QuizAudit",
                                new
                                {
                                    area = "AkibaQuiz.Api"
                                })
                            .Permission(
                                QuizPermissions.ViewQuizAudit));
                });

            return ValueTask.CompletedTask;
        }
    }
}

