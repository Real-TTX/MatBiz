using MatBiz.Contracts.Companies;
using MatBiz.Domain.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Kernel.Companies;

/// <summary>
/// X-04: one sample company per further country beside Klangwerk, with its master data and bank account: „Alpenklang Handels GmbH" in Vienna
/// (EUR, Austrian profile) and „Seeklang AG" in Zurich (CHF, Swiss profile, a QR-IBAN for the QR-bill). The currency follows the country. It
/// runs right after <see cref="CompanyDemo"/> and leaves <see cref="DemoContext.CompanyId"/> alone, so every later seeder still works in Klangwerk;
/// nobody is made a member (the administrator finds them under the companies of the installation). Only what is missing is added.
/// </summary>
public sealed class CountryCompaniesDemo(CompanyService companies, CompanyCreationService creation, IBizHost host) : IDemoData
{
    /// <summary>The key under which the Austrian company's key is remembered.</summary>
    public const string AustriaKey = "company.alpenklang";

    /// <summary>The key under which the Swiss company's key is remembered.</summary>
    public const string SwitzerlandKey = "company.seeklang";

    public int Order => 11;

    public string Key => "company.countries";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await CompanyAsync(context, AustriaKey, new CompanyInput
        {
            Name = "Alpenklang Handels GmbH",
            Street = "Mariahilfer Stra\u00dfe 88",
            PostalCode = "1070",
            City = "Wien",
            Country = "AT",
            Email = "office@alpenklang.example",
            Website = "https://alpenklang.example",
            Phone = "+43 1 555 0140",
            Manager = "Gesch\u00e4ftsf\u00fchrerin: Theresa Gruber",
            TaxNumber = "12 345/6789",
            VatId = "ATU12345678",
            Register = "Handelsgericht Wien, FN 123456a",
            Language = "de",
            TimeZone = "Europe/Vienna",
        }, new BankAccountInput(null, "Gesch\u00e4ftskonto", "Erste Bank", "AT61 1904 3002 3457 3201", "GIBAATWWXXX", null, IsDefault: true), ct);

        await CompanyAsync(context, SwitzerlandKey, new CompanyInput
        {
            Name = "Seeklang AG",
            Street = "Bahnhofstrasse 10",
            PostalCode = "8001",
            City = "Z\u00fcrich",
            Country = "CH",
            Email = "info@seeklang.example",
            Website = "https://seeklang.example",
            Phone = "+41 44 555 01 50",
            Manager = "Verwaltungsrat: Luca Meier",
            VatId = "CHE-123.456.789 MWST",
            Register = "Handelsregister des Kantons Z\u00fcrich",
            Language = "de",
            TimeZone = "Europe/Zurich",
        }, new BankAccountInput(null, "QR-Konto", "Kantonalbank", "CH44 3199 9123 0008 8901 2", null, null, IsDefault: true), ct);
    }

    private async Task CompanyAsync(DemoContext context, string key, CompanyInput input, BankAccountInput bank, CancellationToken ct)
    {
        var slug = Slug.From(input.Name!);
        var found = (await companies.ListAsync(new CompanyQuery(Search: slug), ct)).Items.FirstOrDefault(c => c.Slug == slug);
        var appId = found?.Id ?? (await creation.CreateAsync(input with { Slug = slug }, editionId: null, ct)).CompanyId;
        var id = await companies.IdOfAsync(appId, ct) ?? throw new InvalidOperationException("A sample company is gone.");
        context.Remember(key, id);
        context.Remember(key, appId);

        using (host.RunAs(BizActor.System(id)))
        {
            if ((await companies.BankAccountsAsync(ct)).Count == 0)
            {
                await companies.SaveBankAccountAsync(bank, revision: null, ct);
            }
        }
    }
}
