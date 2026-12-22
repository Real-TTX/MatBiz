using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents;

/// <summary>The stationery of a company (V-07): its own, saved with a revision, checked at its fields, set by an industry where nothing was chosen.</summary>
[Collection(DocumentsCollection.Name)]
public sealed class StationeryTests(DocumentsFactory app)
{
    [DatabaseFact]
    public async Task A_company_does_not_see_the_stationery_of_another()
    {
        var first = await app.CompanyAsync("Briefpapier A");
        var second = await app.CompanyAsync("Briefpapier B");
        await StationeryAsync(first, s => s.SaveAsync(new StationeryInput { Design = "lines", AccentColor = "#8B5E3C", Signature = "Danke!" }, 0));

        var own = await StationeryAsync(first, s => s.GetAsync());
        Assert.Equal(("lines", "#8b5e3c", "Danke!", true), (own.Design, own.AccentColor, own.Signature, own.IsSaved));

        var other = await StationeryAsync(second, s => s.GetAsync());
        Assert.Equal(("classic", "classic", "medium", MatBiz.Host.Platform.AppPlatform.Accent, false, 0L), (other.Design, other.Layout, other.LogoSize, other.AccentColor, other.IsSaved, other.Revision));
        Assert.Null(other.Signature);
        Assert.Equal(4, other.DefaultFooterColumns.Count);
    }

    [DatabaseFact]
    public async Task Saving_with_an_old_revision_is_a_conflict()
    {
        var company = await app.CompanyAsync("Briefpapier");
        var saved = await StationeryAsync(company, s => s.SaveAsync(new StationeryInput { Design = "accent" }, 0));
        Assert.Equal(1, saved.Revision);
        var again = await StationeryAsync(company, s => s.SaveAsync(saved.ToInput() with { Layout = "right" }, saved.Revision));
        Assert.Equal(("accent", "right"), (again.Design, again.Layout));

        await Assert.ThrowsAsync<BizConflictException>(() => StationeryAsync(company, s => s.SaveAsync(new StationeryInput { Design = "lines" }, saved.Revision)));
        Assert.Equal("accent", (await StationeryAsync(company, s => s.GetAsync())).Design);

        // a standard footer sent back unchanged is kept as none
        var standard = await StationeryAsync(company, s => s.SaveAsync(again.ToInput() with { FooterColumns = [.. again.DefaultFooterColumns.Select(c => c.Replace("\n", "\r\n", StringComparison.Ordinal))] }, again.Revision));
        Assert.Empty(standard.FooterColumns);
        var own = await StationeryAsync(company, s => s.SaveAsync(standard.ToInput() with { FooterColumns = ["{Name}", "", "IBAN {Iban}"] }, standard.Revision));
        Assert.Equal(["{Name}", "", "IBAN {Iban}"], own.FooterColumns);
    }

    [DatabaseFact]
    public async Task A_colour_that_is_none_is_refused_at_its_field()
    {
        var company = await app.CompanyAsync("Briefpapier");
        var colour = await Assert.ThrowsAsync<BizException>(() => StationeryAsync(company, s => s.SaveAsync(new StationeryInput { AccentColor = "teal" }, 0)));
        Assert.Equal(("invalid_color", StationeryService.AccentColorField), (colour.Code, colour.Field));

        var design = await Assert.ThrowsAsync<BizException>(() => StationeryAsync(company, s => s.SaveAsync(new StationeryInput { Design = "baroque" }, 0)));
        Assert.Equal(("invalid", StationeryService.DesignField), (design.Code, design.Field));

        var footer = await Assert.ThrowsAsync<BizException>(() => StationeryAsync(company, s => s.SaveAsync(new StationeryInput { FooterColumns = ["a", "b", "c", "d", "e"] }, 0)));
        Assert.Equal(("too_many", StationeryService.FooterField), (footer.Code, footer.Field));
        Assert.False((await StationeryAsync(company, s => s.GetAsync())).IsSaved);

        // only whoever may change the master data
        var refused = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<StationeryService>().GetAsync()));
        Assert.Equal("forbidden", refused.Code);
    }

    [DatabaseFact]
    public async Task A_footer_with_too_many_lines_is_refused()
    {
        var company = await app.CompanyAsync("Briefpapier");
        string Lines(int count) => string.Join('\n', Enumerable.Range(1, count).Select(i => "Zeile " + i));

        var refused = await Assert.ThrowsAsync<BizException>(() => StationeryAsync(company, s => s.SaveAsync(new StationeryInput { FooterColumns = ["{Name}", Lines(100)] }, 0)));
        Assert.Equal(("too_many", StationeryService.FooterField), (refused.Code, refused.Field));
        Assert.Equal(StationeryService.FooterField, (await Assert.ThrowsAsync<BizException>(() => StationeryAsync(company, s => s.SampleAsync(new StationeryInput { FooterColumns = [Lines(13)] })))).Field);

        // twelve lines in each of four columns are drawn; empty lines take no room and do not count
        var most = new StationeryInput { FooterColumns = [Lines(12), Lines(12).Replace("\n", "\n\n", StringComparison.Ordinal), Lines(12), Lines(12)] };
        Assert.NotEmpty(await StationeryAsync(company, s => s.SampleAsync(most)));
        Assert.Equal(4, (await StationeryAsync(company, s => s.SaveAsync(most, 0))).FooterColumns.Count);
    }

    [DatabaseFact]
    public async Task An_own_footer_keeps_the_tax_id()
    {
        var company = await app.CompanyAsync("Briefpapier");
        await MasterAsync(company, c => c with { VatId = "DE318204667", TaxNumber = "12/345/67890", Street = "Kai 5" });

        // the numbers left out: the VAT id comes back under the last column
        var saved = await StationeryAsync(company, s => s.SaveAsync(new StationeryInput { FooterColumns = ["{Name}\n{Street}"] }, 0));
        var footer = await FooterAsync();
        Assert.Equal("USt-IdNr. DE318204667", footer[^1]);
        Assert.Equal("Kai 5", footer[^2]);

        // typed by hand, with spaces: it stays as it was typed, once
        saved = await StationeryAsync(company, s => s.SaveAsync(new StationeryInput { FooterColumns = ["{Name}", "USt-ID DE 318 204 667"] }, saved.Revision));
        Assert.Single(await FooterAsync(), l => l.Replace(" ", string.Empty, StringComparison.Ordinal).Contains("DE318204667", StringComparison.Ordinal));

        // on a sale at home the tax number is enough
        saved = await StationeryAsync(company, s => s.SaveAsync(new StationeryInput { FooterColumns = ["{Name}", "Steuernr. {TaxNumber}"] }, saved.Revision));
        Assert.DoesNotContain(await FooterAsync(), l => l.Contains("DE318204667", StringComparison.Ordinal));

        // a company without a VAT id: its tax number; without both: nothing
        await MasterAsync(company, c => c with { VatId = null });
        await StationeryAsync(company, s => s.SaveAsync(new StationeryInput { FooterColumns = ["{Name}"] }, saved.Revision));
        Assert.Equal("Steuernummer 12/345/67890", (await FooterAsync())[^1]);
        await MasterAsync(company, c => c with { TaxNumber = null });
        Assert.Single(await FooterAsync());

        async Task<List<string>> FooterAsync() =>
            await PrintedFooterAsync(company, (await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 10m)))).Id);
    }

    [DatabaseFact]
    public async Task An_intra_eu_invoice_names_the_vat_id_of_the_seller_beside_its_tax_number()
    {
        var company = await app.CompanyAsync("Briefpapier");
        await MasterAsync(company, c => c with { VatId = "DE318204667", TaxNumber = "12/345/67890" });
        var saved = await StationeryAsync(company, s => s.SaveAsync(new StationeryInput { FooterColumns = ["{Name}", "Steuernr. {TaxNumber}"] }, 0));
        var goods = DocumentsFactory.Input((1m, 100m)) with
        {
            Contact = new DocumentPartyDto { Name = "Bistro Lyon", Country = "FR", IsBusiness = true, VatId = "FR40303265045" },
            BillingAddress = new DocumentAddressDto { Name = "Bistro Lyon", Street = "Rue 1", PostalCode = "69001", City = "Lyon", Country = "FR" },
            TaxCase = "intra-eu-supply",
        };

        // § 14a UStG wants the VAT ids of both sides: the tax number is no substitute here
        string[] both = ["Steuernr. 12/345/67890", "USt-IdNr. DE318204667"];
        Assert.Equal(both, (await IssuedFooterAsync(TestDocumentsModule.Bill, goods)).TakeLast(2));
        Assert.Equal(both, (await IssuedFooterAsync(TestDocumentsModule.Bill, goods with { TaxCase = "eu-service" })).TakeLast(2));

        // the document that takes one back names it too
        var note = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, goods)));
        var counter = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(note.Id, new CounterInput())));
        Assert.Equal(both, (await PrintedFooterAsync(company, counter.Id)).TakeLast(2));

        // a sale at home keeps the footer as the company wrote it
        Assert.Equal("Steuernr. 12/345/67890", (await IssuedFooterAsync(TestDocumentsModule.Bill, DocumentsFactory.Input((1m, 100m))))[^1]);

        // a footer that has the VAT id already gets no second one
        await StationeryAsync(company, s => s.SaveAsync(new StationeryInput { FooterColumns = ["{Name}", "USt-ID DE 318 204 667\nSteuernr. {TaxNumber}"] }, saved.Revision));
        Assert.Equal(["USt-ID DE 318 204 667", "Steuernr. 12/345/67890"], (await IssuedFooterAsync(TestDocumentsModule.Bill, goods)).TakeLast(2));

        async Task<List<string>> IssuedFooterAsync(string type, DocumentInput input) =>
            await PrintedFooterAsync(company, (await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(type, input)))).Id);
    }

    [DatabaseFact]
    public async Task The_sample_changes_with_the_stationery_and_an_industry_sets_only_what_was_not_chosen()
    {
        var company = await app.CompanyAsync("Briefpapier");
        var classic = await StationeryAsync(company, s => s.SampleAsync(new StationeryInput()));
        var accent = await StationeryAsync(company, s => s.SampleAsync(new StationeryInput { Design = "accent", AccentColor = "#e11d48" }));
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], classic.Take(4));
        Assert.NotEqual(classic, accent);

        await StationeryAsync(company, s => s.SaveAsync(new StationeryInput { Design = "lines" }, 0));
        var section = JsonDocument.Parse("""{"design": "accent", "accentColor": "#8b5e3c", "logoSize": "huge", "colour": "red"}""").RootElement;
        var changes = await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var step = sp.GetServices<Kernel.Editions.IEditionStep>().Single(s => s.Section == "templates");
            var preview = await step.PreviewAsync(section, default);
            await step.ApplyAsync(section, default);
            return preview;
        });
        Assert.Equal(
            [(EditionChangeKind.Skip, "design"), (EditionChangeKind.Set, "accentColor"), (EditionChangeKind.Unavailable, "logoSize"), (EditionChangeKind.Unavailable, "colour")],
            changes.Select(c => (c.Kind, c.Key)));
        var now = await StationeryAsync(company, s => s.GetAsync());
        Assert.Equal(("lines", "#8b5e3c", "medium"), (now.Design, now.AccentColor, now.LogoSize));
    }

    [DatabaseFact]
    public async Task The_page_and_the_api_save_the_stationery_and_draw_the_sample()
    {
        var company = await app.CompanyAsync("Briefpapier");
        var client = app.ClientAs(TestActors.Person(company, KernelRights.CompanyManage));
        var page = await client.AssertPageAsync("/Company/Stationery");
        Assert.Contains("href=\"/Company/Stationery\"", page, StringComparison.Ordinal);

        // the hint is one short sentence, the placeholders are folded under it
        var text = WebUtility.HtmlDecode(page);
        Assert.Contains("Leer lassen f\u00fcr den Fu\u00df aus den Stammdaten.</p>", text, StringComparison.Ordinal);
        Assert.Matches("(?s)<details[^>]*><summary>Platzhalter.*\\{Iban\\}.*</details>", System.Text.RegularExpressions.Regex.Replace(text, @">\s+<", "><"));

        using (var sample = await client.GetAsync(new Uri("/Company/Stationery?handler=Sample", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, sample.StatusCode);
            Assert.Equal("image/png", sample.Content.Headers.ContentType?.MediaType);
        }

        using (var wrong = await client.PostFormAsync("/Company/Stationery", new Dictionary<string, string> { ["Design"] = "classic", ["AccentColor"] = "blau", ["Revision"] = "0" }))
        {
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("Das ist keine Farbe", WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var saved = await client.PostFormAsync("/Company/Stationery", new Dictionary<string, string>
               {
                   ["Design"] = "lines", ["Layout"] = "centered", ["LogoSize"] = "large", ["AccentColor"] = "#123456", ["Signature"] = "Danke!", ["Revision"] = "0",
                   ["Footer[0]"] = "{Name}", ["Footer[1]"] = "", ["Footer[2]"] = "", ["Footer[3]"] = "",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var api = await client.GetJsonAsync<StationeryDto>(ClientKit.Api + "company/stationery");
        Assert.Equal(("lines", "centered", "large", "#123456", 1L), (api.Design, api.Layout, api.LogoSize, api.AccentColor, api.Revision));
        Assert.Equal(["{Name}"], api.FooterColumns);

        using (var put = await client.PutAsJsonAsync(ClientKit.Api + "company/stationery", api.ToInput() with { Design = "accent", Revision = 1 }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        using (var stale = await client.PutAsJsonAsync(ClientKit.Api + "company/stationery", api.ToInput() with { Revision = 1 }, PageKit.Json))
        {
            await ClientKit.ProblemAsync(stale, HttpStatusCode.Conflict, ApiCodes.Conflict);
        }

        using (var bad = await client.PutAsJsonAsync(ClientKit.Api + "company/stationery", api.ToInput() with { AccentColor = "#12", Revision = 2 }, PageKit.Json))
        {
            var problem = await ClientKit.ProblemAsync(bad, (HttpStatusCode)422, "invalid_color");
            Assert.Equal("AccentColor", problem.GetProperty("field").GetString());
        }

        using (var png = await client.PostAsJsonAsync(ClientKit.Api + "company/stationery/sample", new StationeryInput { Design = "accent" }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, png.StatusCode);
            Assert.Equal("image/png", png.Content.Headers.ContentType?.MediaType);
        }

        // without the right to change the master data: neither page nor API
        var person = app.ClientAs(TestActors.Person(company));
        using (var forbidden = await person.GetAsync(new Uri("/Company/Stationery", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        using (var api403 = await person.GetAsync(new Uri(ClientKit.Api + "company/stationery", UriKind.Relative)))
        {
            await ClientKit.ProblemAsync(api403, HttpStatusCode.Forbidden, ApiCodes.Forbidden);
        }
    }

    /// <summary>The lines of the footer in the print model stored at the issue.</summary>
    private Task<List<string>> PrintedFooterAsync(long company, Guid document) => app.AsAsync(TestActors.Admin(company), async sp =>
    {
        var artifact = await sp.GetRequiredService<KernelDbContext>().Set<DocumentArtifact>().AsNoTracking()
            .SingleAsync(a => a.DocumentAppId == document && a.Kind == DocumentArtifactKind.PrintModel);
        return JsonSerializer.Deserialize<StoredPrintModel>(artifact.Content, StoredPrintModel.Json)!.Stationery.FooterColumns.SelectMany(c => c).ToList();
    });

    private Task MasterAsync(long company, Func<CompanyInput, CompanyInput> change) => app.AsAsync(TestActors.Admin(company), async sp =>
    {
        var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
        await sp.GetRequiredService<CompanyService>().SaveAsync(master.Id, change(master.ToInput()), master.Revision);
    });

    private Task<T> StationeryAsync<T>(long company, Func<StationeryService, Task<T>> action) =>
        app.AsAsync(TestActors.Admin(company), sp => action(sp.GetRequiredService<StationeryService>()));
}
