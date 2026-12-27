using System.Security.Claims;
using AkibaQuiz.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using OrchardCore.Admin;
using OrchardCore.Modules;
using OrchardCore.Security;
using OrchardCore.Security.Permissions;
using OrchardCore.Users;

namespace AkibaQuiz.Api.Accounts.Registration;

/// <summary>Does not create, change or remove roles. Fail closed if unsafe.</summary>
[Feature(RegistrationFeature.Id)]
public sealed class StandardRoleGuard(RoleManager<IRole> roles, IAuthorizationService authorization,
    IEnumerable<IPermissionProvider> providers)
{
    public async Task<bool> IsSafeAsync()
    {
        var role = await roles.FindByNameAsync(AccountFeature.StandardRole);
        if (role is null || !string.Equals(await roles.GetRoleNameAsync(role), AccountFeature.StandardRole, StringComparison.Ordinal) ||
            !roles.SupportsRoleClaims || (await roles.GetClaimsAsync(role)).Count != 0)
            return false;
        // Do not assume an empty AkibaMember role is enough: evaluate the
        // anonymous and authenticated effective permissions as well.
        var member = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, AccountFeature.StandardRole) }, "REG-B2-test"));
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        var forbidden = new List<Permission>
        {
            QuizPermissions.ViewQuizCatalog, QuizPermissions.ManageQuizQuestions,
            QuizPermissions.ManageQuizGames, QuizPermissions.ManageQuizReferences,
            QuizPermissions.DeleteQuizContent, QuizPermissions.ViewQuizAudit,
            AdminPermissions.AccessAdminPanel, AdminPermissions.ManageAdminSettings,
            UsersPermissions.ManageUsers, UsersPermissions.ViewUsers, UsersPermissions.ListUsers,
            UsersPermissions.EditUsers, UsersPermissions.DeleteUsers, UsersPermissions.AssignRoleToUsers,
            new Permission("ManageRoles"), new Permission("ManageFeatures")
        };
        foreach (var provider in providers)
            forbidden.AddRange((await provider.GetPermissionsAsync()).Where(p => p.IsSecurityCritical));
        foreach (var permission in forbidden.DistinctBy(p => p.Name))
            if (await authorization.AuthorizeAsync(member, permission) || await authorization.AuthorizeAsync(anonymous, permission))
                return false;
        return true;
    }
}
