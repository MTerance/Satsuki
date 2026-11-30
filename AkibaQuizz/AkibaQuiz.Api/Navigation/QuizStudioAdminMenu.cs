using Microsoft.Extensions.Localization;
using AkibaQuiz.Api.Security;
using OrchardCore.Navigation;
using System;
using System.Collections.Generic;
using System.Text;

namespace AkibaQuiz.Api.Navigation
{
    public sealed class QuizStudioAdminMenu : INavigationProvider
    {
        private readonly IStringLocalizer<QuizStudioAdminMenu> _localizer;

        public QuizStudioAdminMenu(IStringLocalizer<QuizStudioAdminMenu> localizer)
        {
            _localizer = localizer;
        }

        public ValueTask BuildNavigationAsync(string name, NavigationBuilder builder)
        {
            if (!string.Equals(name, "admin", StringComparison.OrdinalIgnoreCase))
            {
                return ValueTask.CompletedTask;
            }

            builder.Add(_localizer["Quiz Studio"], "5", menu =>
            {
                menu
                    .Add(_localizer["Banque de contenu"], "1", item => item
                        .Action("Index", "QuizStudio", new { area = "AkibaQuiz.Api" })
                        .Permission(QuizPermissions.ViewQuizCatalog));
                menu
                    .Add(_localizer["Références"], "2", item => item
                        .Action("Index", "QuizReferences", new { area = "AkibaQuiz.Api" })
                        .Permission(QuizPermissions.ManageQuizReferences));
                menu
                    .Add(_localizer["Journal d'audit"], "3", item => item
                    .Action("Index", "QuizAudit", new { area = "AkibaQuiz.Api" })
                    .Permission(QuizPermissions.ViewQuizAudit));

            });
            return ValueTask.CompletedTask;
        }




    }
}
