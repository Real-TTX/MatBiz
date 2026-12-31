using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.TestBase;

/// <summary>The demo data: seeders in their order, as the system, only what is missing, never without being asked.</summary>
public sealed class DemoTests
{
    [DatabaseFact]
    public async Task The_seeder_runs_twice_and_changes_nothing_the_second_time()
    {
        await using var app = new BizFactory();
        var seeder = app.Services.GetRequiredService<DemoSeeder>();

        var first = await seeder.RunAsync();
        var afterFirst = await NotesAsync(app, first.CompanyId);
        var second = await seeder.RunAsync();
        var afterSecond = await NotesAsync(app, second.CompanyId);

        Assert.Contains(afterFirst, n => n.Title == "Beispielfirma Klangwerk");
        Assert.Equal(afterFirst, afterSecond);
        Assert.Equal(first.GetAppId("sample.note"), second.GetAppId("sample.note"));
        Assert.Single(afterSecond, n => n.Title == "Beispielfirma Klangwerk");

        // the sample company is made once (K-02), and every later seeder worked in it; beside it one company per further country (X-04) and one per industry (B-02)
        Assert.Equal(first.CompanyId, second.CompanyId);
        Assert.Equal(first.Get(CompanyDemo.CompanyKey), first.CompanyId);
        var companies = await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().ListAsync(new CompanyQuery()));
        Assert.Equal(
            [
                "Alpenklang Handels GmbH", "Audiovertrieb S\u00fcd GmbH", "Caf\u00e9 Elbblick GmbH", "Elektro Brandt GmbH", "Klangwerk HiFi GmbH", "Nordkurs Beratung GmbH", "Regalwerk S\u00fcd GmbH",
                "Seeklang AG",
            ],
            companies.Items.Select(c => c.Name).Order(StringComparer.Ordinal));
        Assert.Equal(first.Get(CountryCompaniesDemo.SwitzerlandKey), second.Get(CountryCompaniesDemo.SwitzerlandKey));
        var swiss = await app.AsAsync(TestActors.System(first.Get(CountryCompaniesDemo.SwitzerlandKey)), sp => sp.GetRequiredService<ICompanyReader>().CurrentAsync());
        Assert.Equal(("CH", "CHF", "CH4431999123000889012"), (swiss.Country, swiss.Currency, Assert.Single(swiss.BankAccounts).Iban));
        var austrian = await app.AsAsync(TestActors.System(first.Get(CountryCompaniesDemo.AustriaKey)), sp => sp.GetRequiredService<ICompanyReader>().CurrentAsync());
        Assert.Equal(("AT", "EUR", "ATU12345678"), (austrian.Country, austrian.Currency, austrian.VatId));
    }

    [DatabaseFact]
    public async Task The_sample_company_has_its_master_data_and_bank_account()
    {
        await using var app = new BizFactory();
        var context = await app.Services.GetRequiredService<DemoSeeder>().RunAsync();

        var company = await app.AsAsync(TestActors.System(context.CompanyId), sp => sp.GetRequiredService<ICompanyReader>().CurrentAsync());

        var k = DemoContext.Klangwerk;
        Assert.Equal(context.GetAppId(CompanyDemo.CompanyKey), company.Id);
        Assert.Equal((k.Name, "klangwerk-hifi-gmbh", k.Street, k.PostalCode, k.City, k.Country), (company.Name, company.Slug, company.Street, company.PostalCode, company.City, company.Country));
        Assert.Equal((k.VatId, "Amtsgericht Hamburg, HRB 148221", k.Email, k.Website), (company.VatId, company.Register, company.Email, company.Website));
        var account = Assert.Single(company.BankAccounts);
        Assert.Equal(("DE34200505501234567890", k.Bic, k.Bank, true), (account.Iban, account.Bic, account.BankName, account.IsDefault));
        Assert.Equal("Klangwerk HiFi GmbH \u00b7 Speicherstra\u00dfe 12 \u00b7 20457 Hamburg", company.SenderLine);
    }

    [DatabaseFact]
    public async Task Seeders_run_in_their_order()
    {
        var log = new List<string>();
        await using var app = BizFactory.With(services =>
        {
            services.AddSingleton(log);
            services.AddDemoData<Late>();
            services.AddDemoData<Early>();
            services.AddDemoData<Middle>();
        });

        var context = await app.Services.GetRequiredService<DemoSeeder>().RunAsync();

        // the company seeder (10) and the sample module's seeder (900) run after these three; each ran as the system and found what the one before remembered
        Assert.Equal(["early System 0", "middle System 1", "late System 2"], log);
        Assert.Equal(2, context.Find("late.count"));
        Assert.NotNull(context.FindAppId("sample.note"));
    }

    [DatabaseFact]
    public async Task Two_seeders_with_one_key_are_refused()
    {
        await using var app = BizFactory.With(services => services.AddDemoData<AlsoSample>());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => app.Services.GetRequiredService<DemoSeeder>().RunAsync());

        Assert.Contains("'sample'", error.Message, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_start_without_the_switch_makes_no_demo_data()
    {
        await using var app = new BizFactory();

        var notes = await NotesAsync(app, DemoContext.DefaultCompanyId);

        Assert.Empty(notes);
    }

    [Fact]
    public void The_sample_company_is_klangwerk()
    {
        var k = DemoContext.Klangwerk;

        Assert.Equal("Klangwerk HiFi GmbH", k.Name);
        Assert.Equal(("Speicherstraße 12", "20457", "Hamburg", "DE"), (k.Street, k.PostalCode, k.City, k.Country));
        Assert.Equal(("HRB 148221", "DE318204667", "DE34 2005 0550 1234 5678 90"), (k.RegisterNumber, k.VatId, k.Iban));
        Assert.Equal(["Hauptlager", "Außenlager", "Werkstatt"], k.Locations);
        Assert.Equal("A-00009", k.ArticleNumber(9));
        Assert.Equal("RE-2026-0412", k.InvoiceNumber(2026, 412));
        Assert.Equal("Hotel Hafenblick KG", k.FirstCustomer);
        Assert.EndsWith(".example", k.Domain, StringComparison.Ordinal);
    }

    // as the system in the company of the demo: German, whatever the culture of the machine
    private static Task<List<Contracts.Sample.SampleNoteDto>> NotesAsync(BizFactory app, long companyId) =>
        app.AsAsync(TestActors.System(companyId), async sp => (await sp.GetRequiredService<SampleService>().ListAsync()).ToList());

    private abstract class Recording(List<string> log, IBizHost host) : IDemoData
    {
        public abstract int Order { get; }

        public abstract string Key { get; }

        public Task SeedAsync(DemoContext context, CancellationToken ct)
        {
            var count = context.Remembered.Count(p => p.Key.EndsWith(".count", StringComparison.Ordinal));
            log.Add($"{Key} {host.Actor.Channel} {count}");
            context.Remember(Key + ".count", count);
            return Task.CompletedTask;
        }
    }

    private sealed class Early(List<string> log, IBizHost host) : Recording(log, host)
    {
        public override int Order => 1;

        public override string Key => "early";
    }

    private sealed class Middle(List<string> log, IBizHost host) : Recording(log, host)
    {
        public override int Order => 2;

        public override string Key => "middle";
    }

    private sealed class Late(List<string> log, IBizHost host) : Recording(log, host)
    {
        public override int Order => 3;

        public override string Key => "late";
    }

    private sealed class AlsoSample : IDemoData
    {
        public int Order => 1;

        public string Key => "sample";

        public Task SeedAsync(DemoContext context, CancellationToken ct) => Task.CompletedTask;
    }
}
