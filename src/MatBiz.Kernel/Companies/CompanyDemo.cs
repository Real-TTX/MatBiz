using MatBiz.Contracts.Companies;
using MatBiz.Domain.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Kernel.Companies;

/// <summary>
/// The sample company of the demo: „Klangwerk HiFi GmbH" with the master data of <see cref="DemoContext.Klangwerk"/> and its bank account,
/// through <see cref="CompanyCreationService"/> with "own choice" (every core module; the seeders of the industries apply theirs later).
/// It runs first (<see cref="Order"/> 10) and sets <see cref="DemoContext.CompanyId"/>, so every later
/// seeder works in it. It finds the company by its slug and adds only what is missing.
/// </summary>
public sealed class CompanyDemo(CompanyService companies, CompanyCreationService creation, IBizHost host) : IDemoData
{
    /// <summary>The key under which the company's key and id are remembered.</summary>
    public const string CompanyKey = "company.klangwerk";

    public int Order => 10;

    public string Key => "company";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var k = DemoContext.Klangwerk;
        var slug = Slug.From(k.Name);
        var found = (await companies.ListAsync(new CompanyQuery(Search: slug), ct)).Items.FirstOrDefault(c => c.Slug == slug);
        var appId = found?.Id ?? (await creation.CreateAsync(
            new CompanyInput
            {
                Name = k.Name,
                Slug = slug,
                Street = k.Street,
                PostalCode = k.PostalCode,
                City = k.City,
                Country = k.Country,
                Email = k.Email,
                Website = k.Website,
                Phone = "+49 40 555 0120",
                ContactName = "Jana Albers",
                ContactPhone = "+49 40 555 0121",
                ContactEmail = "jana.albers@" + k.Domain,
                Manager = "Gesch\u00e4ftsf\u00fchrer: Jonas Dierksen",
                TaxNumber = "48/123/45678",
                VatId = k.VatId,
                Register = k.RegisterCourt + ", " + k.RegisterNumber,
                Currency = "EUR",
                Language = "de",
                TimeZone = k.TimeZone,
            },
            editionId: null,
            ct)).CompanyId;

        var id = await companies.IdOfAsync(appId, ct) ?? throw new InvalidOperationException("The sample company is gone.");
        context.CompanyId = id;
        context.Remember(CompanyKey, id);
        context.Remember(CompanyKey, appId);

        using (host.RunAs(BizActor.System(id)))
        {
            if ((await companies.BankAccountsAsync(ct)).Count == 0)
            {
                await companies.SaveBankAccountAsync(new BankAccountInput(null, "Gesch\u00e4ftskonto", k.Bank, k.Iban, k.Bic, null, IsDefault: true), revision: null, ct);
            }
        }
    }
}
