using MatBiz.Contracts;
using MatBiz.Host.Accounts.Models;
using MatBiz.Host.Accounts.Security;
using MatBiz.Host.Data;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace MatBiz.Host.Accounts;

/// <summary>The secret of the second step as the page shows it while it is set up: the key, the address for the app, the QR code as SVG.</summary>
/// <param name="Secret">The key in Base32 (to type into an app by hand).</param>
/// <param name="Uri">The <c>otpauth://</c> address.</param>
/// <param name="QrSvg">The QR code of <paramref name="Uri"/> as an SVG document.</param>
internal sealed record TwoFactorEnrollment(string Secret, string Uri, string QrSvg);

/// <summary>The secrets of the second step, protected with data protection (purpose <see cref="Purpose"/>).</summary>
internal sealed class TotpSecrets(IDataProtectionProvider provider)
{
    /// <summary>The purpose of the protector.</summary>
    public const string Purpose = "MatBiz.Accounts.Totp.v1";

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public string Protect(string secret) => _protector.Protect(secret);

    public string Unprotect(string stored) => _protector.Unprotect(stored);
}

/// <summary>How recovery codes are written and kept.</summary>
internal static class RecoveryCodes
{
    /// <summary>The codes a person gets at once.</summary>
    public const int Count = 10;

    /// <summary>A code as typed: without hyphens and spaces.</summary>
    public static string Normalize(string? input) =>
        (input ?? string.Empty).Replace("-", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);

    /// <summary>The context of the hash of a code: the person (the same code of another person has another hash).</summary>
    public static string Context(long personId) => "recovery:" + personId.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// The second step of the person who acts (port of generation 2's <c>TwoFactorService</c>): set up with a QR code, valid only after the first
/// right code, a code works once, ten recovery codes shown once and kept as hashes. The check at the sign-in is
/// <see cref="SignInService.VerifySecondFactorAsync"/>.
/// </summary>
internal sealed class TwoFactorService(HostDbContext db, IBizHost host, TotpSecrets secrets, SessionCache cache, IAuditLog audit)
{
    /// <summary>The name an authenticator app shows.</summary>
    public const string Issuer = "MatBiz";

    /// <summary>Starts (or starts again) the setup: a new secret that counts only after the first right code.</summary>
    /// <exception cref="BizException"><c>forbidden</c> (nobody), <c>already_set_up</c>.</exception>
    public async Task<TwoFactorEnrollment> BeginEnrollmentAsync(CancellationToken ct = default)
    {
        var account = await OwnAsync(ct);
        if (account.Totp is { IsConfirmed: true })
        {
            throw new BizException("already_set_up", "account.Error.SecondStepThere");
        }

        var secret = Totp.NewSecret();
        if (account.Totp is null)
        {
            account.Totp = new AccountTotp { AccountId = account.Id };
        }

        account.Totp.Secret = secrets.Protect(secret);
        account.Totp.LastUsedStep = 0;
        await db.SaveChangesAsync(ct);
        return Describe(account.Email, secret);
    }

    /// <summary>The setup under way (the page shows it again after a wrong code); null when there is none.</summary>
    public async Task<TwoFactorEnrollment?> PendingAsync(CancellationToken ct = default)
    {
        var account = await OwnAsync(ct);
        return account.Totp is { IsConfirmed: false } totp ? Describe(account.Email, secrets.Unprotect(totp.Secret)) : null;
    }

    /// <summary>Confirms the setup with the first code; returns the recovery codes (shown once) or null when the code is wrong.</summary>
    public async Task<IReadOnlyList<string>?> ConfirmEnrollmentAsync(string? code, CancellationToken ct = default)
    {
        var account = await OwnAsync(ct, withCodes: true);
        if (account.Totp is not { IsConfirmed: false } totp)
        {
            return null;
        }

        var step = Totp.Verify(secrets.Unprotect(totp.Secret), code, host.Clock.GetUtcNow(), totp.LastUsedStep);
        if (step is null)
        {
            return null;
        }

        totp.IsConfirmed = true;
        totp.LastUsedStep = step.Value;
        var codes = NewCodes(account.Id, totp);
        await db.SaveChangesAsync(ct);
        cache.InvalidateUser(account.Id);
        await audit.WriteAsync("account.second-step-on", SignInService.Record(account), account.Email, ct);
        return codes;
    }

    /// <summary>Removes the second step of the actor's own account.</summary>
    public async Task DisableAsync(CancellationToken ct = default)
    {
        var account = await OwnAsync(ct);
        await RemoveAsync(account, ct);
    }

    /// <summary>Removes the second step of another account (only an administrator): the person can set it up anew.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task ResetAsync(Guid appId, CancellationToken ct = default)
    {
        if (!host.Actor.IsAdmin)
        {
            throw AccountService.Forbidden();
        }

        var account = await db.Account.Include(a => a.Totp).FirstOrDefaultAsync(a => a.AppId == appId, ct) ?? throw AccountService.NotFound();
        await RemoveAsync(account, ct);
    }

    /// <summary>Ten new recovery codes that replace the old ones (shown once).</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_second_step</c>.</exception>
    public async Task<IReadOnlyList<string>> NewRecoveryCodesAsync(CancellationToken ct = default)
    {
        var account = await OwnAsync(ct, withCodes: true);
        if (account.Totp is not { IsConfirmed: true } totp)
        {
            throw new BizException("no_second_step", "account.Error.NoSecondStep");
        }

        var codes = NewCodes(account.Id, totp);
        await db.SaveChangesAsync(ct);
        return codes;
    }

    /// <summary>The recovery codes of the actor that were not used yet.</summary>
    public async Task<int> RemainingRecoveryCodesAsync(CancellationToken ct = default)
    {
        var personId = host.Actor.PersonId ?? throw AccountService.Forbidden();
        return await db.AccountRecoveryCode.CountAsync(r => r.AccountTotp!.AccountId == personId && r.AccountTotp.IsConfirmed && r.UsedDate == null, ct);
    }

    private async Task RemoveAsync(Account account, CancellationToken ct)
    {
        if (account.Totp is { } totp)
        {
            db.AccountTotp.Remove(totp);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("account.second-step-off", SignInService.Record(account), account.Email, ct);
        }

        cache.InvalidateUser(account.Id);
    }

    private List<string> NewCodes(long personId, AccountTotp totp)
    {
        db.AccountRecoveryCode.RemoveRange(totp.RecoveryCodes);
        totp.RecoveryCodes.Clear();
        var codes = new List<string>(RecoveryCodes.Count);
        for (var i = 0; i < RecoveryCodes.Count; i++)
        {
            var code = PasswordHasher.RandomCode(10);
            codes.Add($"{code[..5]}-{code[5..]}");
            totp.RecoveryCodes.Add(new AccountRecoveryCode { CodeHash = PasswordHasher.HashToken(code, RecoveryCodes.Context(personId)) });
        }

        return codes;
    }

    private async Task<Account> OwnAsync(CancellationToken ct, bool withCodes = false)
    {
        var personId = host.Actor.PersonId ?? throw AccountService.Forbidden();
        IQueryable<Account> query = withCodes
            ? db.Account.Include(a => a.Totp).ThenInclude(t => t!.RecoveryCodes)
            : db.Account.Include(a => a.Totp);
        return await query.FirstOrDefaultAsync(a => a.Id == personId, ct) ?? throw AccountService.Forbidden();
    }

    /// <summary>The setup as the page shows it; the QR code is an SVG document (the page draws it as an image: no inline style reaches the page).</summary>
    private static TwoFactorEnrollment Describe(string email, string secret)
    {
        var uri = Totp.Uri(Issuer, email, secret);
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        var svg = new SvgQRCode(data).GetGraphic(5);
        return new TwoFactorEnrollment(secret, uri, svg);
    }
}
