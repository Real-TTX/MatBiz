using System.Net;
using System.Net.Http.Json;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>The API and the pages of the taxes (S-01): what they answer, to whom, and with the module switched off.</summary>
[Collection(TaxCollection.Name)]
public sealed class TaxPageTests(TaxFactory app)
{
    private static readonly string[] Reads = ["vat-returns?year=2026", "vat-returns/2026-05", "vat-returns/2026-05/fields/81/documents", "recapitulative/2026-05", "oss/2026-Q2", "rates", "cases", "small-business"];

    private static readonly string[] Pages = ["/tax", "/tax/Fields?period=2026-05&field=81", "/tax/Recapitulative?period=2026-05", "/tax/Oss?period=2026-Q2", "/tax/Rates", "/tax/Cases"];

    [DatabaseFact]
    public async Task The_api_answers_the_return_and_its_statements()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 1000m);
        await app.InvoiceOnAsync(admin, await app.FrenchAsync(admin), InMay(5), 100m, change: Case(TaxCaseKeys.IntraEuSupply));
        using var client = app.ClientAs(admin);

        var may = await client.GetJsonAsync<VatReturnDto>(TaxApi + "vat-returns/2026-05");
        Assert.Equal((190m, VatReturnState.Draft), (may.Payable, may.State));
        var below = await client.GetJsonAsync<VatDocumentsDto>(TaxApi + "vat-returns/2026-05/fields/81/documents?page=1&pageSize=10");
        Assert.Equal((1, 1000m, 190m), (below.Documents.Matching, below.Field.Base, below.Field.Tax));
        var recapitulative = await client.GetJsonAsync<RecapitulativeDto>(TaxApi + "recapitulative/2026-05");
        Assert.Equal(("FR40303265045", 100m), (recapitulative.Rows[0].VatId, recapitulative.Goods));
        Assert.Equal("2026-Q2", (await client.GetJsonAsync<OssDto>(TaxApi + "oss/2026-Q2")).Period);

        var check = await client.PostJsonAsync<object, TaxCheckDto>(TaxApi + "vat-returns/2026-05/check", new { });
        Assert.True(check.Passed, string.Join(" ", check.Points.Select(p => p.Title)));
        var kept = await client.PostJsonAsync<VatFinalizeInput, VatReturnDto>(TaxApi + "vat-returns/2026-05/finalize", new VatFinalizeInput(may.Stamp));
        Assert.Equal(VatReturnState.Final, kept.State);
        var submitted = await client.PostJsonAsync<VatSubmittedInput, VatReturnListDto>(TaxApi + "vat-returns/" + kept.ReturnId + "/submitted", new VatSubmittedInput(new DateOnly(2026, 6, 9), "T-1"));
        Assert.Equal((VatReturnState.Submitted, "T-1"), (submitted.State, submitted.Reference));
        Assert.Equal(kept.ReturnId, Assert.Single(await client.GetJsonAsync<List<VatReturnListDto>>(TaxApi + "vat-returns?year=2026")).Id);
        using (var csv = await client.GetAsync(new Uri(TaxApi + "vat-returns/2026-05/csv", UriKind.Relative)))
        {
            Assert.Equal((HttpStatusCode.OK, "text/csv"), (csv.StatusCode, csv.Content.Headers.ContentType!.MediaType));
        }

        // what is no period
        foreach (var bad in new[] { "vat-returns/2026-13", "recapitulative/abc", "oss/2026-05" })
        {
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "period_invalid"), await AnswerAsync(client, bad));
        }

        // a rate and a case
        var rate = await client.PostJsonAsync<RateInput, RateDto>(TaxApi + "rates", new RateInput("DE", "standard", 20m, new DateOnly(2027, 1, 1)));
        using (var put = await client.PutAsJsonAsync(TaxApi + "rates/" + rate.Id + "?revision=" + rate.Revision, new RateInput("DE", "standard", 21m, new DateOnly(2027, 1, 1)), PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        using (var stale = await client.PutAsJsonAsync(TaxApi + "rates/" + rate.Id + "?revision=" + rate.Revision, new RateInput("DE", "standard", 22m, new DateOnly(2027, 1, 1)), PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }

        using (var gone = await client.DeleteAsync(new Uri(TaxApi + "rates/" + rate.Id, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, gone.StatusCode);
        }

        using (var put = await client.PutAsJsonAsync(TaxApi + "cases/export", new CaseSettingInput(Active: false), PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        Assert.False((await client.GetJsonAsync<List<TaxCaseDto>>(TaxApi + "cases")).Single(c => c.Key == "export").Active);
        Assert.True(company > 0);
    }

    [DatabaseFact]
    public async Task Without_the_right_nothing_is_told()
    {
        var (company, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 1000m);
        using var nobody = app.ClientAs(TestActors.Person(company, "invoicing.read", "payments.read", TaxModule.Export, TaxModule.Returns, TaxModule.Manage));
        foreach (var path in Reads)
        {
            Assert.Equal((path, HttpStatusCode.Forbidden, "forbidden"), await NamedAsync(nobody, path));
        }

        foreach (var page in Pages)
        {
            using var answer = await nobody.GetAsync(new Uri(page, UriKind.Relative));
            Assert.True(answer.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound or HttpStatusCode.Redirect, page + " " + answer.StatusCode);
            Assert.DoesNotContain("1.000,00", await answer.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        // who reads does not change, export or finalize
        using var reader = app.ClientAs(TestActors.Person(company, TaxModule.Read));
        using (var post = await reader.PostJsonAsync(TaxApi + "vat-returns/2026-05/finalize", new VatFinalizeInput()))
        {
            Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        }

        using (var post = await reader.PostJsonAsync(TaxApi + "rates", new RateInput("DE", "standard", 20m, InMay(1))))
        {
            Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await AnswerAsync(reader, "vat-returns/2026-05/csv")).Status);
        var html = await reader.TextAsync("/tax?period=2026-05&check=true");
        foreach (var absent in new[] { "tax-csv", "tax-pdf", "tax-check", "tax-finalize" })
        {
            Assert.DoesNotContain("id=\"" + absent + "\"", html, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("tax-rate-new", await reader.TextAsync("/tax/Rates"), StringComparison.Ordinal);
        foreach (var page in new[] { "/tax/Rate", "/tax/Case?key=export", "/tax/Submitted?period=2026-05" })
        {
            using var answer = await reader.GetAsync(new Uri(page, UriKind.Relative));
            Assert.NotEqual(HttpStatusCode.OK, answer.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task Switched_off_there_is_nothing_and_documents_go_on()
    {
        var (company, admin, contact) = await StartAsync();
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("DE", "standard", 16m, InMay(1))));
        await app.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Tax));
        try
        {
            using var client = app.ClientAs(admin);
            foreach (var path in Reads)
            {
                Assert.Equal((path, HttpStatusCode.NotFound, "module_off"), await NamedAsync(client, path));
            }

            foreach (var page in Pages)
            {
                using var answer = await client.GetAsync(new Uri(page, UriKind.Relative));
                Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
            }

            // an invoice needs no module for its tax: the rates of the country hold
            Assert.Equal(19m, (await app.InvoiceOnAsync(admin, contact, InMay(5), 100m)).Totals.Tax);
        }
        finally
        {
            await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Tax, withRequirements: true));
        }

        Assert.Equal(16m, (await app.InvoiceOnAsync(admin, contact, InMay(6), 100m)).Totals.Tax);
        Assert.True(company > 0);
    }

    [DatabaseFact]
    public async Task The_page_checks_finalizes_and_notes_the_submission()
    {
        var (_, admin, contact) = await StartAsync();
        await app.InvoiceOnAsync(admin, contact, InMay(4), 38_463m);
        using var client = app.ClientAs(admin);
        var html = await client.AssertPageAsync("/tax", "Steuer");
        Assert.Contains("data-period=\"2026-05\"", html, StringComparison.Ordinal);
        Assert.Contains("data-field=\"81\" data-documents=\"1\" data-base=\"38463\" data-tax=\"7307.97\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"tax-payable\" data-value=\"7307.97\"", html, StringComparison.Ordinal);
        Assert.Contains("F\u00e4llig am 10.06.2026", html, StringComparison.Ordinal);
        Assert.DoesNotContain("tax.", Visible(html), StringComparison.Ordinal);

        // the filters keep the order of the form
        Assert.DoesNotContain("data-field=\"86\"", await client.TextAsync("/tax?period=2026-05&show=values"), StringComparison.Ordinal);
        var input = await client.TextAsync("/tax?period=2026-05&show=input");
        Assert.True(input.Contains("data-field=\"66\"", StringComparison.Ordinal) && !input.Contains("data-field=\"81\"", StringComparison.Ordinal));

        const string checking = "/tax?period=2026-05&check=true";
        html = await client.TextAsync(checking);
        Assert.Contains("id=\"tax-check\" data-passed=\"true\"", html, StringComparison.Ordinal);
        using (var wrong = await client.PostFormAsync(checking, new Dictionary<string, string> { ["Stamp"] = "old" }, "/tax?handler=Finalize&period=2026-05"))
        {
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("Die Zahlen haben sich ge\u00e4ndert", WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        var stamp = (await app.ReturnAsync(admin, May)).Stamp;
        using (var kept = await client.PostFormAsync(checking, new Dictionary<string, string> { ["Stamp"] = stamp }, "/tax?handler=Finalize&period=2026-05"))
        {
            Assert.Equal((HttpStatusCode.Redirect, "/tax?period=2026-05"), (kept.StatusCode, kept.Headers.Location?.OriginalString));
        }

        const string submitting = "/tax/Submitted?period=2026-05";
        using (var late = await client.PostFormAsync(submitting, new Dictionary<string, string> { ["Date"] = "2026-06-20" }))
        {
            Assert.Equal(HttpStatusCode.OK, late.StatusCode);
        }

        using (var done = await client.PostFormAsync(submitting, new Dictionary<string, string> { ["Date"] = "2026-06-09", ["Reference"] = "4711" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        }

        html = await client.TextAsync("/tax?period=2026-05");
        Assert.Contains("data-state=\"Submitted\"", html, StringComparison.Ordinal);
        Assert.Contains("Abgegeben am 09.06.2026 \u00b7 4711", html, StringComparison.Ordinal);
        Assert.Contains("data-kept=\"2026-05\"", html, StringComparison.Ordinal);

        using (var csv = await client.GetAsync(new Uri("/tax?period=2026-05&handler=Csv", UriKind.Relative)))
        {
            Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        }

        using (var pdf = await client.GetAsync(new Uri("/tax?period=2026-05&handler=Pdf", UriKind.Relative)))
        {
            Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        }

        // later a document comes in: the difference is on the page, with the way to the documents of now
        await app.InvoiceOnAsync(admin, contact, InMay(30), 100m);
        html = await client.TextAsync("/tax?period=2026-05");
        Assert.Contains("data-difference-payable=\"19\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"tax-correct\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"tax-fields-which\"", await client.TextAsync("/tax/Fields?period=2026-05&field=81"), StringComparison.Ordinal);
        Assert.Contains("data-base=\"38563\"", await client.TextAsync("/tax/Fields?period=2026-05&field=81&current=true"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Every_page_shows_in_both_languages_and_every_country()
    {
        foreach (var country in new[] { "DE", "AT", "CH" })
        {
            var company = await app.CompanyAsync("Seiten", country);
            var admin = TestActors.Admin(company);
            await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin), InMay(4), 1000m);
            foreach (var language in new[] { "de", "en" })
            {
                using var client = app.ClientAs(admin with { Language = language });
                foreach (var page in Pages.Append("/tax?period=2026-Q2&check=true").Append("/tax/Rate").Append("/tax/Case?key=taxable"))
                {
                    if (country != "DE" && page.Contains("Fields", StringComparison.Ordinal))
                    {
                        continue; // the German number is no field there
                    }

                    var html = await client.AssertPageAsync(page);
                    Assert.DoesNotContain("tax.", Visible(html), StringComparison.Ordinal);
                }
            }

            var own = await app.ClientAs(admin).TextAsync("/tax?period=2026-05");
            Assert.Equal(country == "DE", own.Contains("data-field=\"81\"", StringComparison.Ordinal));
            Assert.Equal(country == "DE", own.Contains("Umsatzsteuer-Voranmeldung Mai 2026", StringComparison.Ordinal));
        }
    }

    [DatabaseFact]
    public async Task Rates_and_cases_are_changed_on_their_pages()
    {
        var (_, admin, _) = await StartAsync();
        using var client = app.ClientAs(admin);
        using (var wrong = await client.PostFormAsync("/tax/Rate", new Dictionary<string, string> { ["Country"] = "DE", ["RateClass"] = "standard", ["Percent"] = "viel", ["ValidFrom"] = "2027-01-01" }))
        {
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        }

        using (var saved = await client.PostFormAsync("/tax/Rate", new Dictionary<string, string> { ["Country"] = "DE", ["RateClass"] = "standard", ["Percent"] = "19,5", ["ValidFrom"] = "2027-01-01" }))
        {
            Assert.Equal((HttpStatusCode.Redirect, "/tax/Rates"), (saved.StatusCode, saved.Headers.Location?.OriginalString));
        }

        var rate = (await app.SettingsAsync(admin, s => s.RatesAsync())).Single(r => r.Id is not null);
        Assert.Equal(19.5m, rate.Percent);
        var edit = "/tax/Rate?id=" + rate.Id;
        Assert.Contains("value=\"19,5\"", await client.TextAsync(edit), StringComparison.Ordinal);
        using (var gone = await client.PostFormAsync(edit, new Dictionary<string, string> { ["Id"] = rate.Id.ToString()!, ["Revision"] = rate.Revision.ToString()! }, "/tax/Rate?handler=Delete"))
        {
            Assert.Equal(HttpStatusCode.Redirect, gone.StatusCode);
        }

        Assert.DoesNotContain(await app.SettingsAsync(admin, s => s.RatesAsync()), r => r.Id is not null);

        // opening a case and saving it as it is changes nothing but the switch
        var before = (await app.SettingsAsync(admin, s => s.CasesAsync())).Single(c => c.Key == "taxable");
        var fields = new Dictionary<string, string> { ["Revision"] = "0", ["Active"] = "false" };
        for (var i = 0; i < before.Fields.Count; i++)
        {
            fields[$"Rows[{i}].Base"] = before.Fields[i].Base ?? string.Empty;
            fields[$"Rows[{i}].Tax"] = before.Fields[i].Tax ?? string.Empty;
        }

        using (var saved = await client.PostFormAsync("/tax/Case?key=taxable", fields))
        {
            Assert.Equal((HttpStatusCode.Redirect, "/tax/Cases"), (saved.StatusCode, saved.Headers.Location?.OriginalString));
        }

        var after = (await app.SettingsAsync(admin, s => s.CasesAsync())).Single(c => c.Key == "taxable");
        Assert.Equal((false, false), (after.Active, after.OwnFields));
        Assert.Equal(before.Fields, after.Fields);
    }

    [DatabaseFact]
    public async Task The_demo_hands_in_the_period_before_the_last_one_once()
    {
        var (company, admin, _) = await StartAsync();
        for (var round = 0; round < 2; round++)
        {
            await app.AsAsync(BizActor.System(company), sp => sp.GetServices<IDemoData>().OfType<TaxDemo>().Single().SeedAsync(new DemoContext(new DateOnly(2026, 6, 15)), default));
        }

        var kept = Assert.Single(await app.ReturnsAsync(admin, r => r.ListAsync(2026)));
        Assert.Equal(("2026-04", VatReturnState.Submitted), (kept.Period, kept.State));
    }

    /// <summary>What a person reads of a page: no tags, no scripts.</summary>
    private static string Visible(string html)
    {
        var main = html[html.IndexOf("<main", StringComparison.Ordinal)..];
        return System.Text.RegularExpressions.Regex.Replace(main, "<script.*?</script>|<[^>]*>", " ", System.Text.RegularExpressions.RegexOptions.Singleline);
    }

    private static async Task<(HttpStatusCode Status, string? Code)> AnswerAsync(HttpClient client, string path)
    {
        using var answer = await client.GetAsync(new Uri(TaxApi + path, UriKind.Relative));
        return (answer.StatusCode, (await DocumentsKit.ProblemAsync(answer)).GetProperty("code").GetString());
    }

    private static async Task<(string Path, HttpStatusCode Status, string? Code)> NamedAsync(HttpClient client, string path)
    {
        var (status, code) = await AnswerAsync(client, path);
        return (path, status, code);
    }

    private async Task<(long Company, BizActor Admin, Guid Contact)> StartAsync()
    {
        var company = await app.CompanyAsync("Steuer");
        var admin = TestActors.Admin(company);
        return (company, admin, await app.CustomerAsync(admin));
    }
}
