using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Mail;
using MatBiz.Host.Accounts.Models;
using MatBiz.Host.Accounts.Security;
using MatBiz.Host.Data;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Accounts;

/// <summary>An open link of a mail as the page <c>/Account/Reset</c> shows it.</summary>
/// <param name="IsInvitation">An invitation (else "Forgot your password?").</param>
/// <param name="Name">The name of the account.</param>
/// <param name="Email">The address of the account.</param>
/// <param name="ExpiresAt">Until when it works (UTC).</param>
internal sealed record AccountLinkDto(bool IsInvitation, string Name, string Email, DateTime ExpiresAt);

/// <summary>What a new password through a link did.</summary>
/// <param name="PersonId">The person.</param>
/// <param name="HasSecondStep">Whether the person signs in with a second step: the sign-in asks for the code first.</param>
internal sealed record PasswordSet(long PersonId, bool HasSecondStep);

/// <summary>
/// What the links in mails do (K-24, port of MatIdentity's <c>AccountMailService</c>): "Forgot your password?" (no hint whether an account
/// exists, at most <see cref="MaxResetsPerHour"/> links an hour), the invitation of a new person (it chooses its password), and setting the
/// password of a link. Both need mail and the public address: the link is <c>{publicUrl}/Account/Reset?token=…</c>, never the host a request names.
/// A mail of an account belongs to no company; it goes out from the company the person last worked in, else its first, else the first active
/// one (an assumption of the plan, see the package K-24), queued as the system of that company.
/// </summary>
internal sealed class AccountMailService(
    HostDbContext db,
    IBizHost host,
    AccountLinkService links,
    IMail mail,
    MailService mails,
    MailQuestion question,
    IMailTemplates templates,
    IKernelSettings settings,
    ICompanyReader company,
    CompanyResolver resolver,
    CompanyMemberService members,
    CompanyService companies,
    SignInService signIn,
    IAuditLog audit,
    ILogger<AccountMailService> logger) : IAccountInvitations
{
    /// <summary>The template of "Forgot your password?".</summary>
    public const string ResetTemplate = "kernel.account.reset";

    /// <summary>The template of an invitation.</summary>
    public const string InvitationTemplate = "kernel.account.invitation";

    /// <summary>The page of both links.</summary>
    public const string ResetPath = "/Account/Reset";

    /// <summary>The most links of "Forgot your password?" an account gets in an hour.</summary>
    public const int MaxResetsPerHour = 3;

    /// <summary>The longest a mail with a link to a new password may have to wait: half the time the link works (<see cref="AccountLinkService.ResetLifetime"/>).</summary>
    public static readonly TimeSpan ResetWait = AccountLinkService.ResetLifetime / 2;

    private static readonly AccountLinkPurpose[] PasswordPurposes = [AccountLinkPurpose.PasswordReset, AccountLinkPurpose.Invitation];

    private DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    /// <summary>The public address of MatBiz without a trailing slash (<c>MAT_PUBLIC_URL</c> wins over <c>publicUrl</c>); null when there is none.</summary>
    public string? PublicUrl()
    {
        var value = settings.Get(KernelSettings.PublicUrl)?.Trim().TrimEnd('/');
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? value : null;
    }

    /// <summary>
    /// Whether mails with links go out at all: for an invitation, which works for seven days and may wait, and for the page "Forgot your password?". A pause
    /// of the mails does not count: the mail to an account that is there may have begun it, and the page must not tell.
    /// </summary>
    public async Task<bool> IsAvailableAsync(CancellationToken ct = default) =>
        PublicUrl() is not null && (await mail.StatusAsync(ct)).Available;

    /// <summary>
    /// The same from what is known, for the sign-in, which never waits for MatCloud (C-05). What was a "no" is asked again beside it, so that the next
    /// visit knows better.
    /// </summary>
    public bool OffersReset()
    {
        if (PublicUrl() is null)
        {
            return false;
        }

        var known = mails.Known();
        if (!known.Available)
        {
            question.Ask();
        }

        return known.Available;
    }

    /// <summary>Whether a mail sent now goes out while its link to a new password still works. Asked for an account that is there, never shown on a page.</summary>
    private async Task<bool> ArrivesInTimeAsync(CancellationToken ct) =>
        PublicUrl() is not null && await mail.StatusAsync(ct) is { Available: true } status && !(status.PausedUntil > host.Clock.GetUtcNow() + ResetWait);

    /// <summary>
    /// "Forgot your password?": a link to the address, when there is an active account with it that has a password or no link to MatIdentity, mail
    /// and the public address are there and the account got fewer than <see cref="MaxResetsPerHour"/> links in the last hour. The caller answers
    /// the same in every case; the mail is only queued, so the answer takes no longer for a known address.
    /// </summary>
    public async Task RequestResetAsync(string? email, CancellationToken ct = default)
    {
        var normalized = EmailAddress.Normalize(email);
        if (normalized.Length == 0 || await db.Account.FirstOrDefaultAsync(a => a.Email == normalized && a.IsActive, ct) is not { } account)
        {
            return;
        }

        // C-02: an account of MatIdentity without a password of its own sets its password there
        if (account is { PasswordHash: null, IdentitySubject: not null } || !await ArrivesInTimeAsync(ct)
            || await links.CountSinceAsync(account.Id, AccountLinkPurpose.PasswordReset, Now.AddHours(-1), ct) >= MaxResetsPerHour)
        {
            return;
        }

        if (await SendAsync(account, AccountLinkPurpose.PasswordReset, invitedBy: null, ct) is { } error)
        {
            logger.LogWarning("The link of a forgotten password for account {PersonId} was not queued: {Reason}", account.Id, error);
            return;
        }

        await audit.WriteAsync("account.reset-requested", SignInService.Record(account), account.Email, ct);
    }

    public async Task<string?> InviteAsync(Guid accountAppId, CancellationToken ct = default)
    {
        if (!host.Actor.IsAdmin)
        {
            throw AccountService.Forbidden();
        }

        var account = await db.Account.FirstOrDefaultAsync(a => a.AppId == accountAppId, ct) ?? throw AccountService.NotFound();
        if (account.PasswordHash is not null)
        {
            throw new BizException("invalid", "account.Invite.HasPassword");
        }

        if (account.IdentitySubject is not null)
        {
            throw new BizException("invalid", "account.Invite.Linked");
        }

        if (!account.IsActive)
        {
            throw new BizException("invalid", "account.Invite.Inactive");
        }

        if (!await IsAvailableAsync(ct))
        {
            return Text.T("account.Invite.Unavailable");
        }

        var invitedBy = host.Actor.DisplayName;
        if (await SendAsync(account, AccountLinkPurpose.Invitation, invitedBy, ct) is { } error)
        {
            return error;
        }

        db.Publish(AccountEvents.Invited, AccountEvents.Version, new AccountEvent(account.AppId, account.Id, account.Email, account.Role));
        await db.SaveChangesAsync(ct);
        await audit.WriteAsync("account.invited", SignInService.Record(account), account.Email, ct);
        return null;
    }

    /// <summary>The open link of <paramref name="key"/> (a reset or an invitation); null when it is used, expired, unknown or the address changed since.</summary>
    public async Task<AccountLinkDto?> FindLinkAsync(string? key, CancellationToken ct = default) =>
        await OpenLinkAsync(key, ct) is { Account: { } account } link ? new AccountLinkDto(link.Purpose == AccountLinkPurpose.Invitation, account.DisplayName, account.Email, link.ExpiresAt) : null;

    /// <summary>
    /// Sets the password of the link: checks the rules, lifts a lock, uses the link up (and every other open one of the account), ends every
    /// session of the person and writes <c>account.password-set</c>. Null when the link does not work (any more); the caller signs the person in.
    /// </summary>
    /// <exception cref="BizException"><c>weak_password</c> at <c>Password</c>.</exception>
    public async Task<PasswordSet?> SetPasswordAsync(string? key, string? password, CancellationToken ct = default)
    {
        if (await OpenLinkAsync(key, ct) is not { Account: { } account } link)
        {
            return null;
        }

        if (PasswordRules.Check(password, account.Email) is { } problem)
        {
            throw new BizException("weak_password", problem, PasswordRules.MinLength) { Field = "Password" };
        }

        using (host.RunAs(SignInService.PersonActor(account)))
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            links.Use(link);
            account.PasswordHash = PasswordHasher.Hash(password!);
            account.PasswordChangedDate = Now;
            account.FailedSignIns = 0;
            account.LockoutEndDate = null;
            await db.SaveChangesAsync(ct);
            foreach (var purpose in PasswordPurposes)
            {
                await links.RevokeAsync(account.Id, purpose, ct);
            }

            await tx.CommitAsync(ct);
            await signIn.EndAllSessionsAsync(account.Id, null, ct);
            await audit.WriteAsync("account.password-set", SignInService.Record(account), Text.In(BizLanguages.Default, link.Purpose == AccountLinkPurpose.Invitation ? "account.Reset.AuditInvitation" : "account.Reset.AuditReset"), ct);
        }

        return new PasswordSet(account.Id, account.Totp is { IsConfirmed: true });
    }

    private async Task<AccountLink?> OpenLinkAsync(string? key, CancellationToken ct) =>
        await links.FindAsync(key, PasswordPurposes, ct) is { Account: { IsActive: true } account } link
        && string.Equals(link.Email, account.Email, StringComparison.OrdinalIgnoreCase)
        && (link.Purpose == AccountLinkPurpose.PasswordReset || account.PasswordHash is null)
            ? link
            : null;

    /// <summary>Makes a link and queues its mail as the system of the sending company; null when it is queued, else why not (then the link is ended).</summary>
    private async Task<string?> SendAsync(Account account, AccountLinkPurpose purpose, string? invitedBy, CancellationToken ct)
    {
        var baseUrl = PublicUrl();
        if (baseUrl is null || await SenderAsync(account.Id, ct) is not { } companyId)
        {
            return Text.T("account.Invite.Unavailable");
        }

        var issued = await links.IssueAsync(account.Id, purpose, account.Email, ct);
        try
        {
            using (host.RunAs(BizActor.System(companyId)))
            {
                var language = BizLanguages.IsSupported(account.Language) ? account.Language : BizLanguages.Default;
                var values = new Dictionary<string, string>
                {
                    ["Name"] = account.DisplayName,
                    ["Link"] = baseUrl + ResetPath + "?token=" + issued.Key,
                    ["ValidUntil"] = Stamp(issued.ExpiresAt, account.TimeZone, language),
                    ["Company"] = (await company.CurrentAsync(ct)).Name,
                    ["InvitedBy"] = string.IsNullOrWhiteSpace(invitedBy) ? Text.In(language, "account.Invite.Administration") : invitedBy,
                };
                var template = purpose == AccountLinkPurpose.Invitation ? InvitationTemplate : ResetTemplate;
                var text = await templates.RenderAsync(template, language, values, ct);
                await mail.QueueAsync(
                    new MailRequest(account.Email, null, text.Subject, text.Body, TemplateKey: template, Record: SignInService.Record(account), DedupKey: "account-link:" + issued.Id, Language: language)
                    {
                        ValidUntil = new DateTimeOffset(DateTime.SpecifyKind(issued.ExpiresAt, DateTimeKind.Utc)),
                    },
                    ct);
            }

            return null;
        }
        catch (BizException ex)
        {
            await links.RevokeAsync(account.Id, purpose, ct);
            return Text.T(ex.TextKey, [.. ex.Args]);
        }
    }

    /// <summary>The company a mail of <paramref name="personId"/> goes out from: the one it last worked in, else its first, else the first active one.</summary>
    private async Task<long?> SenderAsync(long personId, CancellationToken ct)
    {
        using (host.RunAs(BizActor.System(companyId: null)))
        {
            if (await resolver.ResolveAsync(personId, isAdmin: false, wantedAppId: null, ct) is { } last)
            {
                return last.Id;
            }

            var choices = await members.ChoicesAsync(personId, isAdmin: false, ct);
            if (choices.Count == 0)
            {
                choices = await members.ChoicesAsync(personId, isAdmin: true, ct);
            }

            return choices.Count == 0 ? null : await companies.IdOfAsync(choices[0].Id, ct);
        }
    }

    /// <summary>A moment as the person reads it: in its zone and language.</summary>
    private static string Stamp(DateTime utc, string zone, string language)
    {
        var local = TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var info) ? TimeZoneInfo.ConvertTimeFromUtc(utc, info) : utc;
        var culture = CultureInfo.GetCultureInfo(language == "en" ? "en-GB" : "de-DE");
        return local.ToString("g", culture);
    }
}
