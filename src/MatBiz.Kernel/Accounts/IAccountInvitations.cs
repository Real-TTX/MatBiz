namespace MatBiz.Kernel.Accounts;

/// <summary>
/// Invitations by mail (K-24), beside <see cref="IAccounts"/>: an administrator makes an account without a password and the person chooses it
/// through a link. The standalone MatBiz implements it in its host (<c>AccountMailService</c>); the pages and the API of <c>MatBiz.Web</c> know only this.
/// </summary>
public interface IAccountInvitations
{
    /// <summary>Whether links by mail can go out: mail is set up and MatBiz knows its public address (<c>publicUrl</c> or <c>MAT_PUBLIC_URL</c>).</summary>
    Task<bool> IsAvailableAsync(CancellationToken ct = default);

    /// <summary>
    /// Sends (again) the invitation of an account that has no password and is not linked to MatIdentity (only an administrator): a new link
    /// "choose your password" (7 days) ends the open one. Null when the mail is queued; else why not, in words (then no link is open).
    /// </summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>, <c>not_found</c>, <c>invalid</c> (the account has a password, is linked or is switched off).</exception>
    Task<string?> InviteAsync(Guid accountAppId, CancellationToken ct = default);
}
