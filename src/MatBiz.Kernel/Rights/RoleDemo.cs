using MatBiz.Contracts.Accounts;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;

namespace MatBiz.Kernel.Rights;

/// <summary>
/// The second person of the demo (order 30, after the test account): Lena Brandt (<c>lena.brandt@klangwerk.example</c>, an account with the
/// role <c>User</c> and the test password of the family) as a member of Klangwerk with the role "Mitarbeit". The end-to-end flow of rights
/// (<c>tests/e2e/flows/15-rights.mjs</c>) signs in as her.
/// </summary>
public sealed class RoleDemo(IAccounts accounts, PeopleService people, RoleService roles) : IDemoData
{
    /// <summary>The address of the demo person.</summary>
    public const string Email = "lena.brandt@klangwerk.example";

    /// <summary>Her password: the test password of every Mat app.</summary>
    public const string Password = "Start12345";

    /// <summary>The key her person is remembered under.</summary>
    public const string PersonKey = "rights.lena";

    public int Order => 30;

    public string Key => "rights";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var found = await accounts.FindByEmailAsync(Email, ct);
        long personId;
        if (found is null)
        {
            var account = await accounts.CreateAsync(new AccountInput { Name = "Lena Brandt", Email = Email, Role = AccountRole.User }, ct);
            await accounts.SetPasswordAsync(account.Id, Password, ct);
            personId = account.PersonId;
        }
        else
        {
            personId = found.Id;
        }

        context.Remember(PersonKey, personId);
        if (context.Find(CompanyDemo.CompanyKey) is null)
        {
            return;
        }

        // the seeders act as the system of Klangwerk: the persons of that company
        if (await people.GetAsync(personId, ct) is null)
        {
            var staff = (await roles.ListAsync(ct)).First(r => r.Key == RoleRules.Staff);
            await people.AddByEmailAsync(Email, [staff.Id], ct);
        }
    }
}
