using OrchardCore.Modules;
using Microsoft.AspNetCore.Identity;
using OrchardCore.Users;

namespace AkibaQuiz.Api.Accounts;

// Only the native identity source is queried. No access to Quizz.db or password
// hashes, no role write, no new user store. Availability is advisory until REG-B.2.
public interface INativeAccountReader
{
    Task<string?> FindStableIdAsync(string id);
    Task<bool> IsPseudoTakenAsync(string pseudo);
    Task<bool> IsEmailTakenAsync(string email);
}

[Feature(AccountFeature.Id)]
public sealed class OrchardAccountReader(UserManager<IUser> users) : INativeAccountReader
{
    public async Task<string?> FindStableIdAsync(string id)
    {
        var user = await users.FindByIdAsync(id);
        return user is null ? null : await users.GetUserIdAsync(user);
    }

    public async Task<bool> IsPseudoTakenAsync(string pseudo) =>
        await users.FindByNameAsync(pseudo) is not null;

    public async Task<bool> IsEmailTakenAsync(string email) =>
        await users.FindByEmailAsync(email) is not null;
}
