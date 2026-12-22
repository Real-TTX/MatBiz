using MatBiz.Kernel.Hosting;

namespace MatBiz.Tests.Support;

/// <summary>
/// Ready actors for <see cref="BizFactory.AsAsync{T}"/> and <see cref="BizFactory.ClientAs"/>. <c>companyId</c> is a number the test chooses
/// or the key of a company made with <see cref="BizFactory.CreateCompanyAsync"/>; they are no accounts (a real one: BizFactory.CreateAccountAsync, K-03).
/// </summary>
public static class TestActors
{
    /// <summary>The person id of <see cref="Admin"/>.</summary>
    public const long AdminId = 1;

    /// <summary>The person id of <see cref="Person"/>.</summary>
    public const long PersonId = 2;

    /// <summary>An administrator of <paramref name="companyId"/>: every right.</summary>
    public static BizActor Admin(long companyId) =>
        Make(AdminId, "Test Admin", companyId, [], isAdmin: true);

    /// <summary>A person of <paramref name="companyId"/> with exactly <paramref name="rights"/> (<c>module.right</c>).</summary>
    public static BizActor Person(long companyId, params string[] rights) =>
        Make(PersonId, "Test Person", companyId, rights, isAdmin: false);

    /// <summary>
    /// A person (<paramref name="personId"/>) without a fixed company: through <see cref="BizFactory.ClientAs"/> each request works in the company
    /// the host resolves for it (membership, the cookie <c>matbiz.company</c>), as a signed-in person does (K-03).
    /// </summary>
    public static BizActor Member(long personId, params string[] rights) =>
        Make(personId, "Test Member " + personId, null, rights, isAdmin: false);

    /// <summary>An administrator of the installation (<paramref name="personId"/>) without a fixed company: resolved per request like <see cref="Member"/>.</summary>
    public static BizActor Administrator(long personId = AdminId) =>
        Make(personId, "Test Admin", null, [], isAdmin: true);

    /// <summary>MatBiz itself, working in <paramref name="companyId"/> (null: across the installation).</summary>
    public static BizActor System(long? companyId) => BizActor.System(companyId);

    /// <summary>Nobody: a browser before the sign-in.</summary>
    public static BizActor Nobody => BizActor.Nobody;

    private static BizActor Make(long personId, string name, long? companyId, IEnumerable<string> rights, bool isAdmin) => new(
        personId,
        name,
        companyId,
        new HashSet<string>(rights, StringComparer.Ordinal),
        isAdmin,
        BizActor.DefaultLanguage,
        BizActor.DefaultTimeZone,
        BizChannel.Browser,
        Guid.NewGuid().ToString("N"));
}
