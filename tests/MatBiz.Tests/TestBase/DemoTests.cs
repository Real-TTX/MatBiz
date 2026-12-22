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
        var afterFirst = await NotesAsync(app);
        var second = await seeder.RunAsync();
        var afterSecond = await NotesAsync(app);

        Assert.Contains(afterFirst, n => n.Title == "Beispielfirma Klangwerk");
        Assert.Equal(afterFirst, afterSecond);
        Assert.Equal(first.GetAppId("sample.note"), second.GetAppId("sample.note"));
        Assert.Single(afterSecond, n => n.Title == "Beispielfirma Klangwerk");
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

        // the sample module's seeder (900) runs after these three; each ran as the system and found what the one before remembered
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

        var notes = await NotesAsync(app);

        Assert.Empty(notes);
    }

    [Fact]
    public void The_sample_company_is_klangwerk()
    {
        var k = DemoContext.Klangwerk;

        Assert.Equal("Klangwerk HiFi GmbH", k.Name);
        Assert.Equal(("Speicherstraße 12", "20457", "Hamburg", "DE"), (k.Street, k.PostalCode, k.City, k.Country));
        Assert.Equal(("HRB 148221", "DE318204667", "DE12 2005 0550 1234 5678 90"), (k.RegisterNumber, k.VatId, k.Iban));
        Assert.Equal(["Hauptlager", "Außenlager", "Werkstatt"], k.Locations);
        Assert.Equal("A-00009", k.ArticleNumber(9));
        Assert.Equal("RE-2026-0412", k.InvoiceNumber(2026, 412));
        Assert.Equal("Hotel Hafenblick KG", k.FirstCustomer);
        Assert.EndsWith(".example", k.Domain, StringComparison.Ordinal);
    }

    // as the system in the company of the demo: German, whatever the culture of the machine
    private static Task<List<Contracts.Sample.SampleNoteDto>> NotesAsync(BizFactory app) =>
        app.AsAsync(TestActors.System(DemoContext.DefaultCompanyId), async sp => (await sp.GetRequiredService<SampleService>().ListAsync()).ToList());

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
