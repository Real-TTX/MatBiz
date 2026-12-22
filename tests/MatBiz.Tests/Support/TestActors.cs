using MatBiz.Kernel.Hosting;

namespace MatBiz.Tests.Support;

/// <summary>
/// Ready actors for <see cref="BizFactory.AsAsync{T}"/> and <see cref="BizFactory.ClientAs"/>. There are no companies or accounts in the
/// database yet: <c>companyId</c> is a number the test chooses (K-02 adds <c>CreateCompanyAsync</c>, K-03 real accounts).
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

    /// <summary>MatBiz itself, working in <paramref name="companyId"/> (null: across the installation).</summary>
    public static BizActor System(long? companyId) => BizActor.System(companyId);

    /// <summary>Nobody: a browser before the sign-in.</summary>
    public static BizActor Nobody => BizActor.Nobody;

    private static BizActor Make(long personId, string name, long companyId, IEnumerable<string> rights, bool isAdmin) => new(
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
