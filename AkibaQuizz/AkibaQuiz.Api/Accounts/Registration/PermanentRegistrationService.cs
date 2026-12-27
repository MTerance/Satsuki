using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using OrchardCore.Email;
using OrchardCore.Modules;
using OrchardCore.Users;
using OrchardCore.Users.Models;
using YesSql;

namespace AkibaQuiz.Api.Accounts.Registration;

public enum RegistrationOutcome { Closed, InvalidInput, Accepted, InvalidActivation, Activated }
public sealed class RegistrationReply(RegistrationOutcome outcome, IReadOnlyList<RegistrationIssue>? issues = null)
{
    public RegistrationOutcome Outcome { get; } = outcome;
    public IReadOnlyList<RegistrationIssue> Issues { get; } = issues ?? Array.Empty<RegistrationIssue>();
}
public interface IPermanentRegistrationService
{
    Task<RegistrationReply> RegisterAsync(RegistrationInput input, CancellationToken ct);
    Task<RegistrationReply> ResendAsync(string? email, CancellationToken ct);
    Task<RegistrationReply> ConfirmAsync(string? code, CancellationToken ct);
}

/// <summary>All writes use the native UserManager and the same tenant YesSql session.</summary>
[Feature(RegistrationFeature.Id)]
public sealed class PermanentRegistrationService(RegistrationSettings settings, RegistrationReadiness readiness,
    RegistrationPolicy policy, AccountRegistrationPreflight preflight, UserManager<IUser> users,
    ISession session, IEmailService emailService, StandardRoleGuard roleGuard, ConfirmationTokenCodec tokens,
    ILogger<PermanentRegistrationService> logger) : IPermanentRegistrationService
{
    public async Task<RegistrationReply> RegisterAsync(RegistrationInput input, CancellationToken ct)
    {
        if (!await readiness.IsReadyAsync(ct)) return new(RegistrationOutcome.Closed);
        var preliminary = policy.Validate(input, settings.TermsVersion);
        if (!preliminary.IsValid) return new(RegistrationOutcome.InvalidInput, preliminary.Issues);
        ConfirmationPayload? payload = null;
        try
        {
            // SQLite serializable transaction before any user read; uniqueness
            // also enforced by the independently validated native index DDL.
            await session.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var check = await preflight.CheckAsync(input, settings.TermsVersion);
            if (!check.IsValid)
            {
                await session.CancelAsync();
                // No public hint about the existence of an e-mail/pseudo.
                return new(RegistrationOutcome.Accepted);
            }
            var user = PendingRegistration.BuildUser(input, settings.TermsVersion, DateTimeOffset.UtcNow);
            var created = await users.CreateAsync(user, input.Password!);
            if (!created.Succeeded || !PendingRegistration.TryGet(user, out payload))
            {
                await session.CancelAsync();
                logger.LogWarning("REG-B2 native account creation did not complete.");
                return new(RegistrationOutcome.Accepted);
            }
            // The email must never be sent for an uncommitted account.
            await session.SaveChangesAsync(ct);
        }
        catch (Exception)
        {
            await session.CancelAsync();
            logger.LogWarning("REG-B2 registration did not complete.");
            return new(RegistrationOutcome.Accepted);
        }
        await NotifyAsync(payload!, ct);
        return new(RegistrationOutcome.Accepted);
    }

    public async Task<RegistrationReply> ResendAsync(string? email, CancellationToken ct)
    {
        if (!await readiness.IsReadyAsync(ct)) return new(RegistrationOutcome.Closed);
        // Re-use the exact email validator; placeholder values are never stored.
        var candidate = new RegistrationInput { Pseudo = "validate_email", Email = email,
            Password = "validation-only", TermsAccepted = true, DisplayedTermsVersion = settings.TermsVersion };
        if (policy.Validate(candidate, settings.TermsVersion).Issues.Contains(RegistrationIssue.EmailInvalid))
            return new(RegistrationOutcome.Accepted);
        ConfirmationPayload? payload = null;
        try
        {
            await session.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var user = await users.FindByEmailAsync(RegistrationPolicy.TrimEmail(email)) as User;
            if (user is null || !PendingRegistration.Rotate(user, DateTimeOffset.UtcNow))
            {
                await session.CancelAsync(); return new(RegistrationOutcome.Accepted);
            }
            var saved = await users.UpdateAsync(user);
            if (!saved.Succeeded || !PendingRegistration.TryGet(user, out payload))
            {
                await session.CancelAsync(); return new(RegistrationOutcome.Accepted);
            }
            await session.SaveChangesAsync(ct);
        }
        catch (Exception)
        {
            await session.CancelAsync();
            logger.LogWarning("REG-B2 resend did not complete.");
            return new(RegistrationOutcome.Accepted);
        }
        await NotifyAsync(payload!, ct);
        return new(RegistrationOutcome.Accepted);
    }

    public async Task<RegistrationReply> ConfirmAsync(string? code, CancellationToken ct)
    {
        if (!await readiness.IsReadyAsync(ct)) return new(RegistrationOutcome.Closed);
        if (!tokens.TryRead(code, out var presented)) return new(RegistrationOutcome.InvalidActivation);
        try
        {
            await session.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var user = await users.FindByIdAsync(presented!.UserId) as User;
            if (user is null || !PendingRegistration.TryGet(user, out var current) || current != presented ||
                !await roleGuard.IsSafeAsync())
            {
                await session.CancelAsync(); return new(RegistrationOutcome.InvalidActivation);
            }
            // Verify our distinct nonce/stamp/expiry before performing native email
            // confirmation. The native token is generated/used internally only;
            // it is never included in the public link or accepted by this endpoint.
            var nativeCode = await users.GenerateEmailConfirmationTokenAsync(user);
            if (!(await users.ConfirmEmailAsync(user, nativeCode)).Succeeded ||
                !(await users.AddToRoleAsync(user, AccountFeature.StandardRole)).Succeeded ||
                user.RoleNames.Count != 1 || !user.RoleNames.Contains(AccountFeature.StandardRole, StringComparer.Ordinal) ||
                !user.EmailConfirmed)
            {
                await session.CancelAsync(); return new(RegistrationOutcome.InvalidActivation);
            }
            PendingRegistration.MarkActivated(user, DateTimeOffset.UtcNow);
            user.LockoutEndUtc = null;
            user.AccessFailedCount = 0;
            user.IsEnabled = true;
            if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
            {
                await session.CancelAsync(); return new(RegistrationOutcome.InvalidActivation);
            }
            // UpdateSecurityStampAsync also persists the modified native user.
            // Commit confirmation + role + enabling + consumed nonce atomically.
            await session.SaveChangesAsync(ct);
            return new(RegistrationOutcome.Activated);
        }
        catch (Exception)
        {
            await session.CancelAsync();
            logger.LogWarning("REG-B2 activation did not complete.");
            return new(RegistrationOutcome.InvalidActivation);
        }
    }

    private async Task NotifyAsync(ConfirmationPayload payload, CancellationToken ct)
    {
        try
        {
            var link = tokens.Link(payload);
            var result = await emailService.SendAsync(new MailMessage
            {
                To = payload.Email, Subject = "Akiba Quiz Show — Activez votre compte",
                TextBody = "Reika vous invite à confirmer votre adresse e-mail. Ouvrez ce lien et confirmez votre inscription (valable 24 h) :\n\n" + link +
                    "\n\nSi vous n'êtes pas à l'origine de cette demande, ignorez ce message."
            }, cancellationToken: ct);
            if (!result.Succeeded) logger.LogWarning("REG-B2 mail provider did not accept a confirmation message; resend available.");
        }
        catch (Exception)
        {
            // The committed account remains pending; never leak token, recipient
            // or provider error details to the response/logs.
            logger.LogWarning("REG-B2 confirmation message could not be sent; resend available.");
        }
    }
}
