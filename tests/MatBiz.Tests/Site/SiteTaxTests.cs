using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Domain.Tax;
using MatBiz.Items.Business;
using MatBiz.Site;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Site;

/// <summary>What the tax wants of the invoices of a site (E-07): § 13b through the tax cases, § 35a as a block at the end, money kept back in the full amount.</summary>
[Collection(SiteCollection.Name)]
public sealed class SiteTaxTests(SiteFactory app)
{
    [DatabaseFact]
    public async Task A_site_for_a_builder_proposes_reverse_charge()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, i => i with { ReverseCharge = true, RetentionPercent = 5m, RetentionDueDate = new DateOnly(2031, 6, 15) });
        await app.MeasureAsync(admin, site, order, Today, "40");
        var draft = await app.ProgressAsync(admin, site);
        var invoice = await app.GetAsync(admin, draft.Invoice.DocumentId);
        Assert.Equal((TaxCaseKeys.ReverseCharge, 800m, 0m, 800m), (invoice.TaxCase, invoice.Totals.Net, invoice.Totals.Tax, invoice.Totals.Gross));

        // kept back is a share of the net amount then
        Assert.Equal(40m, draft.Invoice.Retention);

        // only a proposal: whoever writes the invoice may choose another case, and the statement follows
        await app.EditAsync(admin, invoice.Id, i => i with { TaxCase = null });
        Assert.Equal(952m, (await app.ProgressAsync(admin, site)).Invoice.Gross);
        Assert.Equal(TaxCaseKeys.ReverseCharge, invoice.TaxCase);
    }

    [DatabaseFact]
    public async Task Gross_prices_do_not_go_with_reverse_charge_and_a_builder_is_no_private_customer()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var order = await app.OrderAsync(admin, i => i with { PriceMode = Domain.PriceMode.Gross }, Line("Innenputz", 10m, 11.90m));
        Assert.Equal("gross_reverse_charge", await CodeAsync(() => app.SiteOfAsync(admin, order, i => i with { ReverseCharge = true })));
        Assert.Equal("private_builder", await CodeAsync(() => app.SiteOfAsync(admin, order, i => i with { ReverseCharge = true, PrivateCustomer = true })));
    }

    [DatabaseFact]
    public async Task A_private_customer_gets_the_labour_block()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (work, goods) = await app.AsAsync(admin, async sp =>
        {
            var items = sp.GetRequiredService<ItemService>();
            return (await items.CreateAsync(new ItemInput { Name = "Maler", Kind = ItemKind.Service, SalesPrice = 50m }), await items.CreateAsync(new ItemInput { Name = "Farbe", SalesPrice = 10m }));
        });
        var (site, order) = await app.SiteAsync(
            admin, i => i with { PrivateCustomer = true }, Line("Maler", 10m, 50m) with { ItemId = work.Id }, Line("Farbe", 10m, 10m) with { ItemId = goods.Id }, Line("Tapezieren", 10m, 20m));
        await app.MeasureAsync(admin, site, order, Today, "4", "5", "5");
        var draft = await app.ProgressAsync(admin, site);
        var invoice = await app.GetAsync(admin, draft.Invoice.DocumentId);

        // nobody said it of the work written by hand: the block would be wrong, so it is missing and said
        Assert.DoesNotContain("Lohnkosten", invoice.ClosingText, StringComparison.Ordinal);
        Assert.Contains((await app.GetAsync(admin, invoice.Id)).Problems, m => m is { Code: "site_labour_missing", Blocking: false });

        await app.EditAsync(admin, invoice.Id, i => i with
        {
            Lines = [i.Lines[0], i.Lines[1], i.Lines[2] with { Extensions = new Dictionary<string, System.Text.Json.JsonElement> { [SiteNames.LabourExtension] = System.Text.Json.JsonSerializer.SerializeToElement(new { percent = "60" }) } }],
        });
        await app.ProgressAsync(admin, site);
        var done = await app.GetAsync(admin, invoice.Id);

        // 200 of the painter and 60 % of 100: 260 net, 49.40 tax
        Assert.Contains("Im Rechnungsbetrag enthaltene Lohnkosten: 309,40", done.ClosingText, StringComparison.Ordinal);
        Assert.Contains("260,00", done.ClosingText, StringComparison.Ordinal);
        Assert.Contains("Lohnkosten", await app.PaperAsync(admin, invoice.Id), StringComparison.Ordinal);
        await app.IssueAsync(admin, (await app.InvoicesAsync(admin, site))[0]);
    }

    [DatabaseFact]
    public async Task Nobody_is_asked_for_labour_when_the_setting_is_off_or_the_customer_is_a_company()
    {
        var (company, admin) = await app.SiteCompanyAsync();
        await app.ConfigureAsync(company, (SiteModule.LabourNoteKey, "false"));
        var (site, order) = await app.SiteAsync(admin, i => i with { PrivateCustomer = true });
        await app.MeasureAsync(admin, site, order, Today, "4");
        var draft = await app.ProgressAsync(admin, site);
        Assert.DoesNotContain((await app.GetAsync(admin, draft.Invoice.DocumentId)).Problems, m => m.Code == "site_labour_missing");
    }

    [DatabaseFact]
    public async Task Money_kept_back_changes_neither_the_amount_nor_the_tax()
    {
        var (_, admin) = await app.SiteCompanyAsync();
        var (site, order) = await app.SiteAsync(admin, i => i with { RetentionPercent = 5m, RetentionDueDate = new DateOnly(2031, 6, 15) });
        await app.MeasureAsync(admin, site, order, Today, "40");
        var issued = await app.IssueProgressAsync(admin, site);
        Assert.Equal((800m, 152m, 952m), (issued.Totals.Net, issued.Totals.Tax, issued.Totals.Gross));
        Assert.Equal(952m, (await app.BalanceAsync(admin, issued.Id)).Open);
        Assert.Equal((47.60m, SiteInvoiceStatus.Issued), ((await app.InvoicesAsync(admin, site))[0].Retention, (await app.InvoicesAsync(admin, site))[0].Status));
    }
}
