namespace MatBiz.Contracts.Accounts;

/// <summary>
/// A person an identity provider (MatIdentity, C-02) signed in, as the accounts need it: the claims <c>sub</c>, <c>email</c>, <c>email_verified</c>,
/// <c>name</c>, <c>preferred_username</c> and the role. No type of MatPlatform: the host translates its person into this one.
/// </summary>
/// <param name="Subject">The claim <c>sub</c>: the stable id of the person at the provider; the account is found by it first.</param>
/// <param name="Email">The claim <c>email</c>: the sign-in name of a new account, and the way to an existing one that is not linked yet.</param>
/// <param name="EmailVerified">The claim <c>email_verified</c>: the provider confirmed <paramref name="Email"/>.</param>
/// <param name="Name">The claim <c>name</c>.</param>
/// <param name="PreferredUserName">The claim <c>preferred_username</c>.</param>
/// <param name="Role">The role claim (<c>admin</c>, <c>user</c>): when it is there it sets the role of the installation at every sign-in.</param>
public sealed record ExternalPerson(string Subject, string? Email, bool EmailVerified, string? Name, string? PreferredUserName, string? Role)
{
    /// <summary>The role of the installation the claim <see cref="Role"/> names; null for none or an unknown value (the local role stays then).</summary>
    public AccountRole? AccountRole => Role?.Trim().ToLowerInvariant() switch
    {
        "admin" => Accounts.AccountRole.Admin,
        "user" => Accounts.AccountRole.User,
        _ => null,
    };
}

/// <summary>What became of an <see cref="ExternalPerson"/>.</summary>
public enum ExternalSignInOutcome
{
    /// <summary>The account linked to the subject (or just linked): sign it in.</summary>
    SignedIn,

    /// <summary>No account had the subject or the address: a new one was made. Sign it in.</summary>
    Created,

    /// <summary>No account has the subject, but one unlinked account has the address: it has to be linked first.</summary>
    LinkRequired,

    /// <summary>The person does not get in (see <see cref="ExternalSignInResult.Reason"/>).</summary>
    Refused,
}

/// <summary>The answer of the external sign-in (C-02).</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="Person">The account to sign in (<see cref="ExternalSignInOutcome.SignedIn"/>, <see cref="ExternalSignInOutcome.Created"/>).</param>
/// <param name="LinkAccountId">The account that matched by its address (<see cref="ExternalSignInOutcome.LinkRequired"/>).</param>
/// <param name="Reason">Why the person was refused: one of <see cref="ExternalSignInReasons"/>.</param>
public sealed record ExternalSignInResult(ExternalSignInOutcome Outcome, PersonDto? Person = null, Guid? LinkAccountId = null, string? Reason = null)
{
    public bool Succeeded => Outcome is ExternalSignInOutcome.SignedIn or ExternalSignInOutcome.Created;

    public static ExternalSignInResult SignedIn(PersonDto person) => new(ExternalSignInOutcome.SignedIn, person);

    public static ExternalSignInResult Created(PersonDto person) => new(ExternalSignInOutcome.Created, person);

    public static ExternalSignInResult LinkRequired(Guid accountId) => new(ExternalSignInOutcome.LinkRequired, LinkAccountId: accountId);

    public static ExternalSignInResult Refused(string reason) => new(ExternalSignInOutcome.Refused, Reason: reason);
}

/// <summary>Why an external sign-in was refused.</summary>
public static class ExternalSignInReasons
{
    /// <summary>The provider sent no <c>sub</c>.</summary>
    public const string NoSubject = "no_subject";

    /// <summary>The provider sent no address: an account is an address, so none is made.</summary>
    public const string NoEmail = "no_email";

    /// <summary>The account of the subject (or of the address) is switched off.</summary>
    public const string Inactive = "inactive";

    /// <summary>The account of the subject (or of the address) was deleted.</summary>
    public const string Deleted = "deleted";

    /// <summary>The account of the address is linked to another subject.</summary>
    public const string LinkedElsewhere = "linked_elsewhere";

    /// <summary>The address is not one an account can have.</summary>
    public const string InvalidEmail = "invalid_email";
}
