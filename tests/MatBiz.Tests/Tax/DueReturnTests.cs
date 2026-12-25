using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Todos;
using MatBiz.Purchasing.Business;
using MatBiz.Tax;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>Which returns stand in "Zu erledigen" (S-01): every period that is over and has none, and nothing of the past of a company that begins.</summary>
[Collection(TaxCollection.Name)]
public sealed class DueReturnTests(TaxFactory app)
{
    [DatabaseFact]
    public async Task With_the_extension_a_return_stays_until_it_is_handed_in()
    {
        await using var own = new TaxFactory();
        var company = await own.CompanyAsync("Steuer");
        var admin = TestActors.Admin(company);
        await own.SetTaxAsync(company, (TaxModule.VatExtension, "true"));
        var contact = await own.CustomerAsync(admin);
        await own.InvoiceOnAsync(admin, contact, InMay(4), 100m);
        Assert.Equal(["2026-05"], await DueAsync(own, company, admin)); // due on 10 July

        // on 1 July June is over too: May is not forgotten nine days before it is due
        own.Clock.Advance(TimeSpan.FromDays(16));
        Assert.Equal(["2026-05", "2026-06"], await DueAsync(own, company, admin));
        Assert.Equal(May, await own.ReturnsAsync(admin, r => r.DuePeriodAsync()));

        // and on 11 July, when it is late
        own.Clock.Advance(TimeSpan.FromDays(10));
        Assert.Equal(["2026-05", "2026-06"], await DueAsync(own, company, admin));

        await HandInAsync(own, admin, May);
        Assert.Equal(["2026-06"], await DueAsync(own, company, admin));
        Assert.Equal(June, await own.ReturnsAsync(admin, r => r.DuePeriodAsync()));
    }

    [DatabaseFact]
    public async Task A_company_that_begins_is_not_asked_for_its_past()
    {
        var (company, admin) = await StartAsync();
        var contact = await app.CustomerAsync(admin);
        for (var month = 1; month <= 5; month++)
        {
            await app.InvoiceOnAsync(admin, contact, new DateOnly(2026, month, 4), 100m);
        }

        Assert.Equal(["2026-05"], await DueAsync(app, company, admin));
    }

    [DatabaseFact]
    public async Task A_hole_between_two_returns_is_due_as_well()
    {
        var (company, admin) = await StartAsync();
        await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin), new DateOnly(2026, 2, 4), 100m);
        await HandInAsync(app, admin, new TaxPeriod(2026, TaxPeriodKind.Month, 1));
        await HandInAsync(app, admin, new TaxPeriod(2026, TaxPeriodKind.Month, 3));

        Assert.Equal(["2026-02", "2026-04", "2026-05"], await DueAsync(app, company, admin));
    }

    [DatabaseFact]
    public async Task From_months_to_quarters_the_rest_of_the_quarter_stays_due()
    {
        var (company, admin) = await StartAsync();
        await HandInAsync(app, admin, new TaxPeriod(2026, TaxPeriodKind.Month, 1));
        await app.SetTaxAsync(company, (TaxModule.VatPeriod, "Quarter"));

        Assert.Equal(["2026-02", "2026-03"], await DueAsync(app, company, admin));
    }

    [DatabaseFact]
    public async Task A_small_business_hands_in_what_it_owes_itself_and_takes_no_input_tax_off()
    {
        await using var own = new TaxFactory();
        var company = await own.CompanyAsync("Steuer");
        var admin = TestActors.Admin(company);
        await own.MasterAsync(company, m => m with { SmallBusiness = true });
        await own.VendorsAsync(admin);
        await own.ApprovedAsync(admin, new SupplierPaper { Number = "A-1" }); // 38.00 of input tax it may not take off
        own.Clock.Advance(TimeSpan.FromDays(16)); // 1 July
        Assert.Empty(await DueAsync(own, company, admin));
        var june = await own.ReturnAsync(admin, June);
        Assert.Equal((0m, 0m, 0m), (june.OutputTax, june.InputTax, june.Payable));

        // a service from France: 19 % of 1000 it owes, without a deduction
        await own.ApprovedAsync(admin, new SupplierPaper { Number = "A-2", SellerVat = "FR40303265045", SellerCountry = "FR", Lines = [new("Montage", 1m, 1000m, Percent: 0m, Category: "AE")], ExemptionReason = "Reverse charge" });
        own.Clock.Advance(TimeSpan.FromDays(31)); // 1 August
        var july = await own.ReturnAsync(admin, new TaxPeriod(2026, TaxPeriodKind.Month, 7));
        Assert.Equal(((1000m, 0m), (0m, 190m), (0m, 0m)), (Of(july, "84"), Of(july, "85"), Of(july, "67")));
        Assert.Equal((190m, 0m, 190m), (july.OutputTax, july.InputTax, july.Payable));
        Assert.Equal(["2026-07"], await DueAsync(own, company, admin));
        await HandInAsync(own, admin, new TaxPeriod(2026, TaxPeriodKind.Month, 7));
        Assert.Empty(await DueAsync(own, company, admin));
    }

    [DatabaseFact]
    public async Task What_a_small_business_took_back_is_not_due()
    {
        await using var own = new TaxFactory();
        var company = await own.CompanyAsync("Steuer");
        var admin = TestActors.Admin(company);
        await own.MasterAsync(company, m => m with { SmallBusiness = true });
        await own.VendorsAsync(admin);
        var wrong = await own.ApprovedAsync(admin, new SupplierPaper { Number = "A-1", SellerVat = "FR40303265045", SellerCountry = "FR", Lines = [new("Montage", 1m, 1000m, Percent: 0m, Category: "AE")], ExemptionReason = "Reverse charge" });
        own.Clock.Advance(TimeSpan.FromDays(16)); // 1 July
        Assert.Equal(["2026-06"], await DueAsync(own, company, admin));

        // the invoice and what took it back both count in June: together nothing, and the point goes
        await own.AsAsync(admin, sp => sp.GetRequiredService<IncomingInvoiceService>().CancelAsync(wrong.Id, "Falsch"));
        Assert.Empty(await DueAsync(own, company, admin));
    }

    [DatabaseFact]
    public async Task Who_becomes_a_small_business_still_hands_in_what_its_sales_owe()
    {
        await using var own = new TaxFactory();
        var company = await own.CompanyAsync("Steuer");
        var admin = TestActors.Admin(company);
        var contact = await own.CustomerAsync(admin);
        await own.InvoiceOnAsync(admin, contact, InMay(4), 1000m);
        await HandInAsync(own, admin, new TaxPeriod(2026, TaxPeriodKind.Month, 3));
        await own.CancelAsync(admin, (await own.InvoiceOnAsync(admin, contact, new DateOnly(2026, 4, 4), 100m)).Id); // April is nothing in the end
        Assert.Equal(["2026-04", "2026-05"], await DueAsync(own, company, admin));

        await own.MasterAsync(company, m => m with { SmallBusiness = true });
        Assert.Equal(["2026-05"], await DueAsync(own, company, admin));
        Assert.Equal(May, await own.ReturnsAsync(admin, r => r.DuePeriodAsync()));

        // from now on without tax: June is nobody's duty
        await own.InvoiceOnAsync(admin, contact, new DateOnly(2026, 6, 12), 500m);
        own.Clock.Advance(TimeSpan.FromDays(16)); // 1 July
        Assert.Equal(["2026-05"], await DueAsync(own, company, admin));
        await HandInAsync(own, admin, May);
        Assert.Empty(await DueAsync(own, company, admin));
    }

    [DatabaseFact]
    public async Task A_quarter_that_was_over_stays_one_when_the_new_year_brings_months()
    {
        await using var own = new TaxFactory();
        var company = await own.CompanyAsync("Steuer");
        var admin = TestActors.Admin(company);
        await own.SetTaxAsync(company, (TaxModule.VatPeriod, "Quarter"));
        own.Clock.Advance(TimeSpan.FromDays(201)); // 2 January 2027
        await HandInAsync(own, admin, new TaxPeriod(2026, TaxPeriodKind.Quarter, 3));
        Assert.Equal(["2026-Q4"], await DueAsync(own, company, admin));

        await own.SetTaxAsync(company, (TaxModule.VatPeriod, "Month"));
        Assert.Equal(["2026-Q4"], await DueAsync(own, company, admin));
        Assert.Equal(new TaxPeriod(2026, TaxPeriodKind.Quarter, 4), await own.ReturnsAsync(admin, r => r.DuePeriodAsync()));
    }

    [DatabaseFact]
    public async Task From_months_to_quarters_the_month_that_is_over_stays_due()
    {
        var (company, admin) = await StartAsync();
        await HandInAsync(app, admin, new TaxPeriod(2026, TaxPeriodKind.Month, 4));
        Assert.Equal(["2026-05"], await DueAsync(app, company, admin));

        // 15 June: the second quarter runs, but April has its return, so May is due as a month
        await app.SetTaxAsync(company, (TaxModule.VatPeriod, "Quarter"));
        Assert.Equal(["2026-05"], await DueAsync(app, company, admin));
        Assert.Equal(May, await app.ReturnsAsync(admin, r => r.DuePeriodAsync()));
    }

    private static async Task HandInAsync(TaxFactory app, BizActor admin, TaxPeriod period)
    {
        var kept = await app.ReturnsAsync(admin, r => r.FinalizeAsync(period, new VatFinalizeInput(AcceptOpen: true)));
        await app.ReturnsAsync(admin, r => r.MarkSubmittedAsync(kept.ReturnId!.Value, new VatSubmittedInput(period.Last.AddDays(1))));
    }

    /// <summary>The periods in "Zu erledigen", the oldest first.</summary>
    internal static async Task<List<string>> DueAsync(TaxFactory app, long company, BizActor actor)
    {
        const string kind = "tax.return.due:";
        await app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
        return [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items
            .Where(t => t.Key!.StartsWith(kind, StringComparison.Ordinal)).Select(t => t.Key![kind.Length..]).Order(StringComparer.Ordinal)];
    }

    private async Task<(long Company, BizActor Admin)> StartAsync()
    {
        var company = await app.CompanyAsync("Steuer");
        return (company, TestActors.Admin(company));
    }
}
