using System.Text.Json;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Shell;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatBiz.Tests.Editions;

/// <summary>What the tests of the industries (B-02 to B-04) share: the app as one of its companies sees it, the file, and the rows of a company.</summary>
public abstract partial class EditionTestBase(BizFactory app)
{
    protected BizFactory App => app;

    protected IModules Modules => app.Services.GetRequiredService<IModules>();

    protected static string Tag() => Guid.NewGuid().ToString("N")[..6];

    /// <summary>The file of the industry <paramref name="id"/> as it ships.</summary>
    protected static EditionFile FileOf(string id)
    {
        var (name, json) = EditionCatalog.Embedded(development: false).Select(s => (s.Name, s.Json)).Single(s => s.Name == id + ".json");
        return EditionFile.Read(name, json);
    }

    protected HttpClient Client(BizActor actor)
    {
        var client = app.ClientAs(actor);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(actor.Language);
        return client;
    }

    protected Task<MenuDto> MenuAsync(BizActor actor) => app.AsAsync(actor, sp => sp.GetRequiredService<MenuService>().BuildAsync());

    protected Task<T> EditionsAsync<T>(BizActor actor, Func<EditionService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<EditionService>()));

    protected List<string> On(long company) => [.. Modules.On(company).Select(m => m.Id).Order(StringComparer.Ordinal)];

    /// <summary>A company nobody chose an industry for: no module is on.</summary>
    protected Task<TestCompany> BareCompanyAsync() => app.AsAsync(TestActors.System(null), async sp =>
    {
        var companies = sp.GetRequiredService<CompanyService>();
        var made = await companies.CreateAsync(new CompanyInput { Name = "Nackt " + Tag() });
        return new TestCompany((await companies.IdOfAsync(made.Id))!.Value, made.Id, made.Slug);
    });

    /// <summary>
    /// The file against the modules there are: every name in it exists, only the modules in <paramref name="missing"/> (recommended ones) do not, and the preview of a bare company knows every section.
    /// </summary>
    protected async Task FileFitsAsync(EditionFile file, params string[] missing)
    {
        Assert.Empty(EditionRules.Problems(file, EditionKnown.Catalog));
        Assert.All(file.Modules.On, id => Assert.True(Modules.Find(id) is not null, id));
        Assert.Equal(missing, file.Modules.Recommended.Where(id => Modules.Find(id) is null));

        var company = await BareCompanyAsync();
        var preview = await EditionsAsync(TestActors.Admin(company.Id), e => e.PreviewAsync(file.Id));
        Assert.All(preview.Sections, s => Assert.True(s.IsApplied, s.Section));
        Assert.Empty(preview.Changes.Where(c => c.Kind == EditionChangeKind.Unavailable && !missing.Contains(c.Key)).Select(c => c.Section + ": " + c.Key));
        Assert.Equal(file.Sections.Select(s => s.Key).Order(), preview.Sections.Select(s => s.Section).Order());
    }

    /// <summary>The words of the industry: the same keys in both languages, each another word than the general one, with its placeholders.</summary>
    protected static void WordsFit(EditionFile file)
    {
        Assert.Equal(file.Terms["de"].Keys.Order(StringComparer.Ordinal), file.Terms["en"].Keys.Order(StringComparer.Ordinal));
        foreach (var (language, terms) in file.Terms)
        {
            foreach (var (key, term) in terms)
            {
                var general = TextCatalog.FindInCatalog(key, language)!;
                Assert.True(general != term, $"{key} ({language}) says what the catalogue says");
                Assert.Equal(Placeholder().Matches(general).Select(m => m.Value).Order(), Placeholder().Matches(term).Select(m => m.Value).Order());
            }
        }
    }

    /// <summary>A company made with the industry has its modules; applying it again changes nothing, and in a company of <paramref name="other"/> it switches nothing off.</summary>
    protected async Task AppliesOnceAsync(EditionFile file, string other)
    {
        var company = await app.CreateCompanyAsync("Neu " + Tag(), file.Id);
        var admin = TestActors.Admin(company.Id);
        Assert.Equal(file.Modules.On.Order(StringComparer.Ordinal), On(company.Id));

        var again = await EditionsAsync(admin, e => e.PreviewAsync(file.Id));
        Assert.True(again.IsCurrent);
        Assert.Empty(again.Changes.Where(c => c.Kind is EditionChangeKind.SwitchOn or EditionChangeKind.Create or EditionChangeKind.Set).Select(c => c.Section + ": " + c.Key));
        var before = await RowsAsync(app, company.Id);
        var second = await EditionsAsync(admin, e => e.ApplyAsync(file.Id));
        Assert.True(second.Succeeded);
        Assert.Empty(second.Changes);
        Assert.Equal(before.Where(NoLog), (await RowsAsync(app, company.Id)).Where(NoLog));

        var more = await app.CreateCompanyAsync("Mehr " + Tag(), other);
        var had = On(more.Id);
        var promised = Values(await EditionsAsync(TestActors.Admin(more.Id), e => e.PreviewAsync(file.Id)));
        Assert.True((await EditionsAsync(TestActors.Admin(more.Id), e => e.ApplyAsync(file.Id))).Succeeded);
        Assert.Equal(promised, Values(await EditionsAsync(TestActors.Admin(more.Id), e => e.PreviewAsync(file.Id))));
        Assert.Empty(had.Concat(file.Modules.On).Except(On(more.Id)));

        static bool NoLog(KeyValuePair<string, long> table) => !table.Key.Contains("Audit", StringComparison.OrdinalIgnoreCase) && !table.Key.Contains("Event", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The settings, number patterns and tiles a preview names, each with its value: what holds after applying.</summary>
    protected static List<(string Section, string Key, string? Value)> Values(EditionPreviewDto preview) =>
        [.. preview.Changes.Where(c => c.Kind != EditionChangeKind.Unavailable && c.Section is EditionRules.Settings or EditionRules.Numbers or EditionRules.Home).Select(c => (c.Section, c.Key, c.Value))];

    /// <summary>An app of its own on <paramref name="day"/> with only the sample company of <typeparamref name="TDemo"/> in it, and the key of that company.</summary>
    protected static async Task<(BizFactory Demo, long Company)> SeededAsync<TDemo>(DateTimeOffset day, string key)
        where TDemo : IDemoData
    {
        var demo = new BizFactory();
        demo.Clock.SetUtcNow(day);
        await using var seeders = demo.Services.CreateAsyncScope();
        var context = new DemoContext(DateOnly.FromDateTime(day.Date));
        using (seeders.ServiceProvider.GetRequiredService<IBizHost>().RunAs(TestActors.System(DemoContext.DefaultCompanyId)))
        {
            await seeders.ServiceProvider.GetServices<IDemoData>().Single(d => d is TDemo).SeedAsync(context, CancellationToken.None);
        }

        return (demo, context.Get(key));
    }

    /// <summary>Days that are hard for dates that follow today: a Sunday in the first days of a year, the last day of a month, the first of one.</summary>
    protected static IReadOnlyList<DateTimeOffset> HardDays { get; } =
        [new(2027, 1, 3, 9, 0, 0, TimeSpan.Zero), new(2026, 8, 31, 9, 0, 0, TimeSpan.Zero), new(2027, 3, 1, 9, 0, 0, TimeSpan.Zero)];

    protected static Task<List<DocumentDto>> InvoicesAsync(BizFactory factory, long company) => factory.AsAsync(TestActors.System(company), async sp =>
    {
        var documents = sp.GetRequiredService<IDocuments>();
        var result = new List<DocumentDto>();
        foreach (var item in (await documents.ListAsync(new DocumentQuery(InvoicingDocuments.Invoice))).Items)
        {
            result.Add((await documents.GetAsync(item.Id))!);
        }

        return result;
    });

    /// <summary>How many rows every table has for <paramref name="company"/>.</summary>
    protected static async Task<SortedDictionary<string, long>> RowsAsync(BizFactory factory, long company)
    {
        await using var connection = new NpgsqlConnection(factory.Database.ConnectionString);
        await connection.OpenAsync();
        var tables = new List<string>();
        await using (var command = new NpgsqlCommand(
            "select quote_ident(c.table_schema) || '.' || quote_ident(c.table_name) from information_schema.columns c join information_schema.tables t using (table_schema, table_name) "
            + "where c.column_name = 'CompanyId' and t.table_type = 'BASE TABLE'", connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        Assert.True(tables.Count > 20, "the tables of the modules are found");
        var rows = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
#pragma warning disable CA2100 // the names come from the catalogue of the database, quoted by it
            await using var command = new NpgsqlCommand($"select count(*) from {table} where \"CompanyId\" = @company", connection);
#pragma warning restore CA2100
            command.Parameters.AddWithValue("company", company);
            rows[table] = (long)(await command.ExecuteScalarAsync())!;
        }

        return rows;
    }

    /// <summary>Values of custom fields.</summary>
    protected static JsonElement Values(params (string Key, object Value)[] values) => JsonSerializer.SerializeToElement(values.ToDictionary(v => v.Key, v => v.Value));

    /// <summary>The tiles of a home page in their order.</summary>
    protected static List<string> TilesOf(string html) => [.. Tile().Matches(html).Select(m => m.Groups[1].Value)];

    /// <summary>What a person reads on a page: no scripts, no tags.</summary>
    protected static string Visible(string html) => Tags().Replace(Scripts().Replace(html, " "), " ");

    [GeneratedRegex(@"\{\d+\}")]
    protected static partial Regex Placeholder();

    [GeneratedRegex("data-tile=\"([^\"]+)\"")]
    protected static partial Regex Tile();

    [GeneratedRegex("<(script|style|svg|template)\\b.*?</\\1>", RegexOptions.Singleline)]
    private static partial Regex Scripts();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();
}
