using System.Text;
using System.Text.Json;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Tax;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Todos;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>The statements beside the return, the company's own rates and cases, the to-dos and the industry (S-01).</summary>
[Collection(TaxCollection.Name)]
public sealed class TaxStatementTests(TaxFactory app)
{
    [DatabaseFact]
    public async Task The_recapitulative_statement_groups_by_vat_id()
    {
        var (company, admin) = await StartAsync();
        var paris = await app.FrenchAsync(admin);
        var vienna = await app.CustomerAsync(admin, c => c with { Name = "Kaffeehaus", Country = "AT", PostalCode = "1010", City = "Wien", VatId = "ATU12345675" });
        await app.InvoiceOnAsync(admin, paris, InMay(4), 100m, change: Case(TaxCaseKeys.IntraEuSupply));
        await app.InvoiceOnAsync(admin, paris, InMay(5), 250m, change: Case(TaxCaseKeys.IntraEuSupply));
        await app.InvoiceOnAsync(admin, paris, InMay(6), 40m, change: Case(TaxCaseKeys.EuService));
        await app.InvoiceOnAsync(admin, vienna, InMay(7), 60m, change: Case(TaxCaseKeys.IntraEuSupply));
        await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin), InMay(7), 999m);

        var statement = await app.StatementsAsync(admin, s => s.RecapitulativeAsync(May));
        Assert.Equal(
            [("ATU12345675", RecapitulativeKind.Goods, 60m, 1), ("FR40303265045", RecapitulativeKind.Goods, 350m, 2), ("FR40303265045", RecapitulativeKind.Service, 40m, 1)],
            statement.Rows.Select(r => (r.VatId, r.Kind, r.Net, r.Documents)));
        Assert.Equal((410m, 40m), (statement.Goods, statement.Services));

        // the same sums as in the return
        var may = await app.ReturnAsync(admin, May);
        Assert.Equal((410m, 40m), (Of(may, "41").Base, Of(may, "21").Base));

        var (name, csv) = await app.StatementsAsync(admin, s => s.RecapitulativeCsvAsync(May));
        Assert.Equal("Zusammenfassende-Meldung-2026-05.csv", name);
        Assert.Contains("FR;40303265045;Caf\u00e9 Lumi\u00e8re;Lieferung;350.00", Encoding.UTF8.GetString(csv), StringComparison.Ordinal);

        // who the customer is learns whoever may read invoices
        var reader = TestActors.Person(company, TaxModule.Read, TaxModule.Export);
        Assert.All((await app.StatementsAsync(reader, s => s.RecapitulativeAsync(May))).Rows, r => Assert.Null(r.Partner));
        Assert.DoesNotContain("Caf\u00e9", Encoding.UTF8.GetString((await app.StatementsAsync(reader, s => s.RecapitulativeCsvAsync(May))).Content), StringComparison.Ordinal);
        Assert.All(statement.Rows, r => Assert.NotNull(r.Partner));
    }

    [DatabaseFact]
    public async Task The_oss_overview_groups_by_country_and_rate()
    {
        var (company, admin) = await StartAsync();
        await app.SetTaxAsync(company, (TaxModule.OssEnabled, "true"), (TaxModule.OssThreshold, "1000"));
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("FR", "standard", 20m, new DateOnly(2026, 1, 1))));
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("AT", "standard", 20m, new DateOnly(2026, 1, 1))));
        var paris = await ConsumerAsync(admin, "FR", "75001", "Paris");
        var vienna = await ConsumerAsync(admin, "AT", "1010", "Wien");
        var oss = Case(TaxCaseKeys.Oss);
        await app.InvoiceOnAsync(admin, paris, InMay(4), 100m, change: oss);
        await app.InvoiceOnAsync(admin, paris, new DateOnly(2026, 4, 4), 200m, change: oss);
        await app.InvoiceOnAsync(admin, vienna, InMay(5), 500m, change: oss);
        await app.InvoiceOnAsync(admin, vienna, new DateOnly(2026, 2, 5), 50m, change: oss); // another quarter, the same year

        var overview = await app.StatementsAsync(admin, s => s.OssAsync(2026, 2));
        Assert.True(overview.Enabled);
        Assert.Equal([("AT", 20m, 1, 500m, 100m), ("FR", 20m, 2, 300m, 60m)], overview.Rows.Select(r => (r.Country, r.Percent, r.Documents, r.Net, r.Tax)));
        Assert.Equal((800m, 160m), (overview.Net, overview.Tax));
        Assert.Equal((2026, 850m, 1000m, TaxLimitLevel.Near), (overview.CurrentYear.Year, overview.CurrentYear.Turnover, overview.CurrentYear.Limit, overview.CurrentYear.Level));
        Assert.Equal((2025, 0m), (overview.PreviousYear.Year, overview.PreviousYear.Turnover));

        // a return of its own: nothing of it in the German one, and nothing forgotten
        var may = await app.ReturnAsync(admin, May);
        Assert.Equal(0m, may.OutputTax);
        Assert.DoesNotContain(may.Notices, n => n.Code == TaxNoticeCodes.Unassigned);
    }

    [DatabaseFact]
    public async Task A_company_rate_overrides_the_profile_and_overlapping_periods_are_refused()
    {
        var (_, admin) = await StartAsync();
        var contact = await app.CustomerAsync(admin);
        var own = await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("DE", "standard", 16m, InMay(10), InMay(20))));

        Assert.Equal(19m, (await app.InvoiceOnAsync(admin, contact, InMay(9), 100m)).Totals.Tax);
        Assert.Equal(16m, (await app.InvoiceOnAsync(admin, contact, InMay(10), 100m)).Totals.Tax);
        Assert.Equal(19m, (await app.InvoiceOnAsync(admin, contact, InMay(21), 100m)).Totals.Tax);

        // another rate has its own fields
        var may = await app.ReturnAsync(admin, May);
        Assert.Equal(((200m, 38m), (100m, 0m), (0m, 16m)), (Of(may, "81"), Of(may, "35"), Of(may, "36")));

        async Task<string?> RefusedAsync(RateInput input) => await CodeAsync(() => app.SettingsAsync(admin, s => s.SaveRateAsync(input)));
        Assert.Equal("rates_overlap", await RefusedAsync(new RateInput("DE", "standard", 17m, InMay(20))));
        Assert.Equal("period_invalid", await RefusedAsync(new RateInput("DE", "standard", 17m, InMay(20), InMay(19))));
        Assert.Equal("percent_invalid", await RefusedAsync(new RateInput("DE", "standard", 19.555m, InMay(25))));
        Assert.Equal("country_unknown", await RefusedAsync(new RateInput("XX", "standard", 19m, InMay(25))));
        Assert.Equal("rate_class_unknown", await RefusedAsync(new RateInput("DE", "nothing", 19m, InMay(25))));
        Assert.Null(await RefusedAsync(new RateInput("DE", "reduced", 5m, InMay(15))));

        // nobody writes over what somebody else changed
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("DE", "standard", 15m, InMay(10), InMay(20)), own.Id, own.Revision));
        Assert.Equal("conflict", await CodeAsync(() => app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("DE", "standard", 14m, InMay(10), InMay(20)), own.Id, own.Revision))));

        // what was issued keeps its rate, also after the own one is gone
        await app.SettingsAsync(admin, async s =>
        {
            await s.DeleteRateAsync(own.Id!.Value);
            return true;
        });
        Assert.Equal((100m, 0m), Of(await app.ReturnAsync(admin, May), "35"));
        Assert.Equal(19m, (await app.InvoiceOnAsync(admin, contact, InMay(11), 100m)).Totals.Tax);
    }

    [DatabaseFact]
    public async Task A_switched_off_case_is_not_offered()
    {
        var (_, admin) = await StartAsync();
        await app.SettingsAsync(admin, s => s.SaveCaseAsync(TaxCaseKeys.Export, new CaseSettingInput(Active: false)));

        var profile = await app.AsAsync(admin, sp => sp.GetRequiredService<ITaxProfiles>().ForCompanyAsync());
        Assert.DoesNotContain(profile.Offered(TaxDirection.Output), c => c.Key == TaxCaseKeys.Export);
        Assert.Contains(profile.Offered(TaxDirection.Output), c => c.Key == TaxCaseKeys.Taxable);
        Assert.False((await app.SettingsAsync(admin, s => s.CasesAsync())).Single(c => c.Key == TaxCaseKeys.Export).Active);

        // another company still has it
        var (_, other) = await StartAsync();
        Assert.Contains((await app.AsAsync(other, sp => sp.GetRequiredService<ITaxProfiles>().ForCompanyAsync())).Offered(TaxDirection.Output), c => c.Key == TaxCaseKeys.Export);
    }

    [DatabaseFact]
    public async Task An_own_note_is_printed_and_issued_documents_keep_their_words()
    {
        var (_, admin) = await StartAsync();
        var contact = await app.CustomerAsync(admin);
        var reverse = Case(TaxCaseKeys.ReverseCharge);
        var first = await app.SettingsAsync(admin, s => s.SaveCaseAsync(TaxCaseKeys.ReverseCharge, new CaseSettingInput(NoteDe: "Eigene Fassung eins")));
        Assert.Equal(("Eigene Fassung eins", true), (first.NoteDe, first.OwnNote));
        var before = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m, change: reverse);
        await app.SettingsAsync(admin, s => s.SaveCaseAsync(TaxCaseKeys.ReverseCharge, new CaseSettingInput(NoteDe: "Eigene Fassung zwei"), first.Revision));
        var after = await app.InvoiceOnAsync(admin, contact, InMay(5), 100m, change: reverse);
        Assert.Equal("conflict", await CodeAsync(() => app.SettingsAsync(admin, s => s.SaveCaseAsync(TaxCaseKeys.ReverseCharge, new CaseSettingInput(), first.Revision))));

        Assert.Contains("Eigene Fassung eins", await app.PaperAsync(admin, before.Id), StringComparison.Ordinal);
        Assert.Contains("Eigene Fassung zwei", await app.PaperAsync(admin, after.Id), StringComparison.Ordinal);

        // empty takes the standard one
        var standard = await app.SettingsAsync(admin, s => s.SaveCaseAsync(TaxCaseKeys.ReverseCharge, new CaseSettingInput(NoteDe: " ")));
        Assert.False(standard.OwnNote);
        Assert.Contains("Steuerschuldnerschaft", standard.NoteDe!, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Own_fields_must_exist_in_the_form_and_move_the_figure()
    {
        var (_, admin) = await StartAsync();
        await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin), InMay(4), 100m, change: Case(TaxCaseKeys.Exempt, "Steuerfrei"));
        Assert.Equal(100m, Of(await app.ReturnAsync(admin, May), "48").Base);

        Task<TaxCaseDto> SaveAsync(params TaxCaseFieldsDto[] fields) => app.SettingsAsync(admin, s => s.SaveCaseAsync(TaxCaseKeys.Exempt, new CaseSettingInput(Fields: fields)));
        Assert.Equal("field_unknown", await CodeAsync(() => SaveAsync(new TaxCaseFieldsDto(null, "99", null, null))));
        Assert.Equal("field_unknown", await CodeAsync(() => SaveAsync(new TaxCaseFieldsDto(null, "66", null, null))));
        var saved = await SaveAsync(new TaxCaseFieldsDto(null, "43", null, null));
        Assert.True(saved.OwnFields);
        var may = await app.ReturnAsync(admin, May);
        Assert.Equal((0m, 100m), (Of(may, "48").Base, Of(may, "43").Base));
    }

    [DatabaseFact]
    public async Task The_tax_section_of_an_edition_is_applied_only_where_the_company_chose_nothing()
    {
        var (company, admin) = await StartAsync();
        await app.SettingsAsync(admin, s => s.SaveCaseAsync(TaxCaseKeys.Export, new CaseSettingInput(Active: true)));
        using var json = JsonDocument.Parse("""{ "period": "Quarter", "cases": { "export": false, "margin": false, "nothing": true }, "other": 1 }""");
        Task<IReadOnlyList<EditionChangeDto>> PreviewAsync() => app.AsAsync(admin, sp => sp.GetServices<IEditionStep>().Single(s => s.Section == EditionRules.Tax).PreviewAsync(json.RootElement, default));

        Assert.Equal(
            [("period", EditionChangeKind.Set), ("cases.export", EditionChangeKind.Skip), ("cases.margin", EditionChangeKind.Set), ("cases.nothing", EditionChangeKind.Unavailable), ("other", EditionChangeKind.Unavailable)],
            (await PreviewAsync()).Select(c => (c.Key, c.Kind)));
        await app.AsAsync(admin, async sp => await sp.GetServices<IEditionStep>().Single(s => s.Section == EditionRules.Tax).ApplyAsync(json.RootElement, default));

        var cases = await app.SettingsAsync(admin, s => s.CasesAsync());
        Assert.Equal((true, false), (cases.Single(c => c.Key == TaxCaseKeys.Export).Active, cases.Single(c => c.Key == TaxCaseKeys.Margin).Active));
        Assert.Equal(new TaxPeriod(2026, TaxPeriodKind.Quarter, 1), await app.ReturnsAsync(admin, r => r.LastPeriodAsync()));
        Assert.DoesNotContain(await PreviewAsync(), c => c.Kind == EditionChangeKind.Set);

        // a period the company chose stays
        await app.SetTaxAsync(company, (TaxModule.VatPeriod, "Month"));
        Assert.Equal(EditionChangeKind.Skip, (await PreviewAsync())[0].Kind);
    }

    [DatabaseFact]
    public async Task The_small_business_limits_warn_at_eighty_percent_and_when_exceeded()
    {
        var (company, admin) = await StartAsync();
        await app.MasterAsync(company, m => m with { SmallBusiness = true });
        var contact = await app.CustomerAsync(admin);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 79_999.99m);
        var limits = await app.StatementsAsync(admin, s => s.SmallBusinessAsync());
        Assert.Equal((79_999.99m, 100_000m, TaxLimitLevel.Below, false), (limits.CurrentYear!.Turnover, limits.CurrentYear.Limit, limits.CurrentYear.Level, limits.Gross));
        Assert.Empty(await TodosAsync(company, admin, "tax.smallbusiness"));

        await app.InvoiceOnAsync(admin, contact, InMay(5), 0.01m);
        var near = Assert.Single(await TodosAsync(company, admin, "tax.smallbusiness"));
        Assert.Equal(("tax.smallbusiness:2026:Near", TodoSeverity.Warn), (near.Key, near.Severity));

        // the invoice that goes over the limit says so before it is issued, and is issued all the same
        var fits = await app.DraftOnAsync(admin, contact, InMay(6), 20_000m);
        Assert.DoesNotContain(fits.Problems, p => p.Code == "tax_small_business_limit");
        var over = await app.DraftOnAsync(admin, contact, InMay(6), 20_000.01m);
        var problem = Assert.Single(over.Problems, p => p.Code == "tax_small_business_limit");
        Assert.False(problem.Blocking);
        await app.IssueAsync(admin, over);
        var exceeded = Assert.Single(await TodosAsync(company, admin, "tax.smallbusiness"));
        Assert.Equal(("tax.smallbusiness:2026:Exceeded", TodoSeverity.Urgent), (exceeded.Key, exceeded.Severity));

        // no return is due for a small business, and nothing of it stands in the form
        Assert.Empty(await TodosAsync(company, admin, "tax.return.due"));
        Assert.All((await app.ReturnAsync(admin, May)).Fields, f => Assert.Equal(0, f.Documents));
    }

    [DatabaseFact]
    public async Task What_the_statements_leave_out_is_counted_and_named()
    {
        var (_, admin) = await StartAsync();
        var paris = await app.FrenchAsync(admin);
        await app.InvoiceOnAsync(admin, paris, InMay(4), 40_000m, change: d => Case(TaxCaseKeys.IntraEuSupply)(d) with { Currency = "PLN" });
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("AT", "standard", 20m, new DateOnly(2026, 1, 1))));
        await app.InvoiceOnAsync(admin, await ConsumerAsync(admin, "AT", "1010", "Wien"), InMay(5), 500m, change: d => Case(TaxCaseKeys.Oss)(d) with { Currency = "SEK" });

        var statement = await app.StatementsAsync(admin, s => s.RecapitulativeAsync(May));
        Assert.Equal((0, 1), (statement.Rows.Count, statement.OtherCurrency));
        var oss = await app.StatementsAsync(admin, s => s.OssAsync(2026, 2));
        Assert.Equal((0, 0m, 1), (oss.Rows.Count, oss.CurrentYear.Turnover, oss.OtherCurrency));
        using var client = app.ClientAs(admin);
        foreach (var page in new[] { "/tax/Recapitulative?period=2026-05", "/tax/Oss?period=2026-Q2" })
        {
            Assert.Contains("1 Beleg in fremder W\u00e4hrung fehlt in den Summen", await client.TextAsync(page), StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task Exempt_sales_stand_beside_the_limit_of_a_small_business()
    {
        var (company, admin) = await StartAsync();
        await app.MasterAsync(company, m => m with { SmallBusiness = true });
        var contact = await app.CustomerAsync(admin);
        await app.InvoiceOnAsync(admin, contact, InMay(4), 10_000m);
        await app.InvoiceOnAsync(admin, contact, InMay(5), 95_000m, change: Case(TaxCaseKeys.Exempt, "Heilbehandlung"));
        await app.InvoiceOnAsync(admin, contact, InMay(6), 700m, change: d => d with { Currency = "USD", EInvoiceFormat = EInvoiceFormat.None });

        // 10,000 of 100,000; only with the 95,000 exempt it would be over
        var limits = await app.StatementsAsync(admin, s => s.SmallBusinessAsync());
        var year = limits.CurrentYear!;
        Assert.Equal((10_000m, 95_000m, TaxLimitLevel.Below, true, 1), (year.Turnover, year.Exempt, year.Level, year.ExceededWithExempt, limits.OtherCurrency));
        Assert.Empty(await TodosAsync(company, admin, "tax.smallbusiness"));
        var html = await app.ClientAs(admin).TextAsync("/tax?period=2026-05");
        Assert.Contains("data-exempt=\"95000\"", html, StringComparison.Ordinal);
        Assert.Contains("data-exceeded-with-exempt", html, StringComparison.Ordinal);
        Assert.Contains("data-left-out=\"1\"", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_hint_at_a_draft_reckons_with_the_turnover_of_the_page()
    {
        var (company, admin) = await StartAsync();
        await app.MasterAsync(company, m => m with { SmallBusiness = true });
        var contact = await app.CustomerAsync(admin);
        var paid = await app.InvoiceOnAsync(admin, contact, InMay(4), 200m, change: d => d with { CashDiscountPercent = 2m, CashDiscountDays = 60 });
        await app.PayAsync(admin, paid.Id, 196m, 4m, new DateOnly(2026, 6, 5));
        var part = await app.InvoiceOnAsync(admin, contact, InMay(5), 100m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, await app.GetAsync(admin, part.Id), 0.5m));
        await app.CancelAsync(admin, (await app.InvoiceOnAsync(admin, contact, InMay(6), 900m)).Id);
        await app.InvoiceOnAsync(admin, contact, new DateOnly(2025, 12, 30), 5000m);
        await app.InvoiceOnAsync(admin, contact, InMay(7), 30m, change: Case(TaxCaseKeys.Exempt, "Steuerfrei"));
        await app.InvoiceOnAsync(admin, contact, InMay(8), 400m, change: d => d with { Currency = "USD", EInvoiceFormat = EInvoiceFormat.None });

        // 200 - 4 of cash discount + 100 - 50
        var page = (await app.StatementsAsync(admin, s => s.SmallBusinessAsync())).CurrentYear!;
        var hint = await app.StatementsAsync(admin, s => s.TurnoverAsync(2026, default));
        Assert.Equal((246m, 246m), (page.Turnover, hint!.Value.Amount));
        Assert.Equal(5000m, (await app.StatementsAsync(admin, s => s.TurnoverAsync(2025, default)))!.Value.Amount);
        Assert.Equal((page.Limit, "EUR"), (hint.Value.Limit, hint.Value.Currency));
    }

    [DatabaseFact]
    public async Task The_fields_of_a_case_are_never_lost()
    {
        var (_, admin) = await StartAsync();
        await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin), InMay(4), 100m);
        Task<TaxCaseDto> SaveAsync(string key, params TaxCaseFieldsDto[] fields) => app.SettingsAsync(admin, s => s.SaveCaseAsync(key, new CaseSettingInput(Fields: fields)));

        // no fields are the standard ones, not none at all
        Assert.False((await SaveAsync(TaxCaseKeys.Taxable)).OwnFields);
        Assert.Equal((100m, 19m), Of(await app.ReturnAsync(admin, May), "81"));
        Assert.Equal("field_unknown", await CodeAsync(() => SaveAsync(TaxCaseKeys.Taxable, [null!])));
        Assert.Equal("fields_missing", await CodeAsync(() => SaveAsync(TaxCaseKeys.Taxable, new TaxCaseFieldsDto(7m, "86", "86", null))));

        // whether the company owes the tax itself says the case, not the fields it has by now
        Assert.True((await CaseAsync(TaxCaseKeys.InputReverseCharge)).SelfAssessed);
        Assert.False((await CaseAsync(TaxCaseKeys.Input)).SelfAssessed);
        Assert.Equal("field_unknown", await CodeAsync(() => SaveAsync(TaxCaseKeys.InputReverseCharge, new TaxCaseFieldsDto(null, null, null, "67"))));

        // without the input tax: a company that must not take it off reports what it owes
        await SaveAsync(TaxCaseKeys.InputReverseCharge, new TaxCaseFieldsDto(null, "84", "85", null));
        await app.VendorsAsync(admin);
        await app.ApprovedAsync(admin, new SupplierPaper { SellerVat = "FR40303265045", SellerCountry = "FR", Lines = [new("Montage", 1m, 1000m, Percent: 0m, Category: "AE")], ExemptionReason = "Reverse charge" });
        var june = await app.ReturnAsync(admin, June);
        Assert.Equal((1000m, 190m, 0m, 190m), (Of(june, "84").Base, Of(june, "85").Tax, Of(june, "67").Tax, june.Payable));

        async Task<TaxCaseDto> CaseAsync(string key) => (await app.SettingsAsync(admin, s => s.CasesAsync())).Single(c => c.Key == key);
    }

    [DatabaseFact]
    public async Task The_return_stays_a_to_do_until_it_is_handed_in()
    {
        var (company, admin) = await StartAsync();
        Assert.Empty(await TodosAsync(company, admin, "tax.return.due")); // nothing to tell yet
        await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin), InMay(4), 100m);

        var due = Assert.Single(await TodosAsync(company, admin, "tax.return.due"));
        Assert.Equal(("tax.return.due:2026-05", "/tax?period=2026-05", new DateOnly(2026, 6, 10)), (due.Key, due.ActionHref, due.DueDate));
        Assert.Equal("Voranmeldung 05/2026 f\u00e4llig", due.Title);
        Assert.Empty(await TodosAsync(company, TestActors.Person(company, TaxModule.Read), "tax.return.due"));

        var kept = await app.ReturnsAsync(admin, r => r.FinalizeAsync(May));
        Assert.Single(await TodosAsync(company, admin, "tax.return.due"));
        await app.ReturnsAsync(admin, r => r.MarkSubmittedAsync(kept.ReturnId!.Value, new VatSubmittedInput(Today)));
        Assert.Empty(await TodosAsync(company, admin, "tax.return.due"));
    }

    private Task<Guid> ConsumerAsync(BizActor actor, string country, string zip, string city) => app.CustomerAsync(actor, c => c with
    {
        Kind = ContactKind.Person, Name = null, FirstName = "Ada", LastName = "Muster " + country, Country = country, PostalCode = zip, City = city,
    });

    private async Task<List<TodoDto>> TodosAsync(long company, BizActor actor, string kind)
    {
        await app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
        return [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Where(t => t.Key!.StartsWith(kind + ":", StringComparison.Ordinal))];
    }

    private async Task<(long Company, BizActor Admin)> StartAsync()
    {
        var company = await app.CompanyAsync("Steuer");
        return (company, TestActors.Admin(company));
    }
}
