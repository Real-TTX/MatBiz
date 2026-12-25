using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Tax;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments.Business;
using MatBiz.Tax;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using MatBiz.Tests.Used;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>The tax in the margin of used goods (E-01) in the VAT return (S-01): its fields, its days, what is missing, and who sees what. 449.00 bought for 249.00 is a margin of 168.07 and 31.93.</summary>
[Collection(TaxCollection.Name)]
public sealed class MarginReturnTests(TaxFactory app)
{
    [DatabaseFact]
    public async Task The_margin_is_in_the_field_of_its_rate_and_the_price_in_none()
    {
        var (_, admin) = await StartAsync();
        await app.InvoiceOnAsync(admin, await app.CustomerAsync(admin), InMay(4), 100m);
        var invoice = await SaleAsync(admin, InMay(5), change: UsedKit.WithDiscount);
        await app.PayAsync(admin, invoice.Id, 440.02m, 8.98m, InMay(8));
        await PaymentsFactory.DispatchAsync(app);

        // 2 % of cash discount lower the margin, not the price a second time: 191.02 with 30.50 in it
        var may = await app.ReturnAsync(admin, May);
        Assert.Equal((100m + 160.52m, 19m + 30.50m), Of(may, "81"));
        Assert.Equal(49.50m, may.OutputTax);
        Assert.All(may.Fields.Where(f => f.Key != "81"), f => Assert.Equal((0m, 0m), (f.Base, f.Tax)));
        Assert.Equal((160.52m, 30.50m), await SumsAsync(admin, May));
        Assert.DoesNotContain(may.Notices, n => n.Code is TaxNoticeCodes.Margin or TaxNoticeCodes.UsedOff or TaxNoticeCodes.Unassigned);
        Assert.True((await app.ReturnsAsync(admin, r => r.CheckAsync(May))).Passed);

        // the sale, its discount, and the other invoice
        var rows = (await app.ReturnsAsync(admin, r => r.DocumentsAsync(May, "81"))).Documents.Items;
        Assert.Equal([(100m, 19m, TaxEntrySource.Invoice), (168.07m, 31.93m, TaxEntrySource.Invoice), (-7.55m, -1.43m, TaxEntrySource.CashDiscount)], rows.Select(r => (r.Base, r.Tax, r.Source)));
        Assert.Equal([invoice.Id, invoice.Id], rows.Where(r => r.TaxCase == TaxCaseKeys.Margin).Select(r => r.DocumentId));
        Assert.All(rows, r => Assert.NotNull(r.Partner));

        var count = Assert.Single(await app.StatementsAsync(admin, s => s.CaseCountsAsync(May)), c => c.Key == TaxCaseKeys.Margin);
        Assert.Equal((19m, 1), (count.Percent, count.Documents));
        Assert.Equal(["81"], count.Fields);
    }

    [DatabaseFact]
    public async Task Return_and_margins_go_by_the_same_day()
    {
        var (_, admin) = await StartAsync();

        // delivered in May and invoiced in June; delivered in June; and one the customer keeps half of
        var late = await SaleAsync(admin, InMay(28), dated: new DateOnly(2026, 6, 2));
        var june = await SaleAsync(admin, new DateOnly(2026, 6, 3), cost: 300m);
        var half = await SaleAsync(admin, InMay(10), gross: 100m, cost: 60m, quantity: 2m);
        await SameAsync((TwoOf(168.07m, 67.23m), TwoOf(31.93m, 12.77m)), (125.21m, 23.79m));

        // a credit note of June counts in June, a cancellation of June in the month of its invoice
        var note = await app.IssueAsync(admin, await app.CreditAsync(admin, half, 1m));
        await SameAsync((235.30m, 44.70m), (125.21m - 33.62m, 23.79m - 6.38m));
        await app.CancelAsync(admin, late.Id);
        await SameAsync((67.23m, 12.77m), (91.59m, 17.41m));

        // document by document: the day of the entry is the day of the document
        var entries = await app.AsAsync(admin, sp => sp.GetRequiredService<IMarginReader>().EntriesAsync(InMay(1), new DateOnly(2026, 6, 30), InvoiceDateKind.TaxDay));
        var documents = await app.AsAsync(admin, sp => sp.GetRequiredService<IInvoiceReader>().IssuedAsync(InMay(1), new DateOnly(2026, 6, 30), InvoiceDateKind.TaxDay));
        Assert.Equal(5, documents.Count);
        Assert.Equal(documents.Select(d => (d.Invoice.AppId, d.TaxDay)).Order(), entries.Select(e => (e.DocumentId, e.TaxDay)).Order());
        Assert.Contains(entries, e => e.DocumentId == note.Id && e.TaxDay == Today);
        Assert.Contains(entries, e => e.DocumentId == june.Id && e.TaxDay == new DateOnly(2026, 6, 3));

        static decimal TwoOf(decimal a, decimal b) => a + b;

        async Task SameAsync((decimal, decimal) inMay, (decimal, decimal) inJune)
        {
            Assert.Equal((inMay, inJune), (Of(await app.ReturnAsync(admin, May), "81"), Of(await app.ReturnAsync(admin, June), "81")));
            Assert.Equal((inMay, inJune), (await SumsAsync(admin, May), await SumsAsync(admin, June)));
        }
    }

    [DatabaseFact]
    public async Task Many_small_margins_and_a_loss_agree_to_the_cent()
    {
        var (_, admin) = await StartAsync();

        // 0.10 each: 0.02 of tax twelve times, not 0.19 of 1.20; what was sold at a loss lowers nothing
        var item = await app.SinglePieceAsync(admin, "Nadel", 1.10m, i => i with { IsUnique = false, PurchasePrice = 1m });
        await app.IssueAsync(admin, await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [.. Enumerable.Repeat(item, 12)], On(InMay(5))));
        await SaleAsync(admin, InMay(6), gross: 100m, cost: 300m);
        await SaleAsync(admin, InMay(7), gross: 33.33m, cost: 20.01m, quantity: 3m);

        var may = await app.ReturnAsync(admin, May);
        Assert.Equal((0.96m + 33.58m, 0.24m + 6.38m), Of(may, "81"));
        Assert.Equal(Of(may, "81"), await SumsAsync(admin, May));
        var rows = (await app.ReturnsAsync(admin, r => r.DocumentsAsync(May, "81"))).Documents.Items;
        Assert.Equal([(0.96m, 0.24m), (33.58m, 6.38m)], rows.Select(r => (r.Base, r.Tax)));
    }

    [DatabaseFact]
    public async Task A_margin_nobody_knows_is_named_and_comes_as_a_correction()
    {
        var (company, admin) = await StartAsync();
        await SaleAsync(admin, InMay(4));
        var item = await app.SinglePieceAsync(admin, "Dual", 300m);
        var draft = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item], On(InMay(5)));
        DocumentDto open = null!;

        // the module is off: no margin is known, whoever asks
        await app.WhileOffAsync(company, ModuleIds.Used, async () =>
        {
            open = await app.IssueAsync(admin, draft);
            var off = await app.ReturnAsync(admin, May);
            Assert.Equal((0m, 0m), Of(off, "81"));
            Assert.Equal((2, (string?)null), Assert.Single(off.Notices, n => n.Code == TaxNoticeCodes.UsedOff) is var n ? (n.Count, n.Href) : default);
            Assert.DoesNotContain(off.Notices, n => n.Code == TaxNoticeCodes.Margin);
            Assert.Equal((TaxCheckCodes.Complete, 2), await OpenPointAsync(admin));
        });

        var may = await app.ReturnAsync(admin, May);
        Assert.Equal((168.07m, 31.93m), Of(may, "81"));
        Assert.DoesNotContain(may.Notices, n => n.Code == TaxNoticeCodes.UsedOff);
        var notice = Assert.Single(may.Notices, n => n.Code == TaxNoticeCodes.Margin);
        Assert.Equal((1, "/used/Margins?period=month&from=2026-05-01&by=TaxDay"), (notice.Count, notice.Href));
        Assert.Equal((TaxCheckCodes.Complete, 1), await OpenPointAsync(admin));
        Assert.StartsWith(open.Number!, (await app.ReturnsAsync(admin, r => r.CheckAsync(May))).Points.Single(p => !p.Passed).Items.Single().Text, StringComparison.Ordinal);

        // the link is for whoever may open the page, and the sale is waiting there
        Assert.Null((await app.ReturnAsync(TestActors.Person(company, TaxModule.Read), May)).Notices.Single(n => n.Code == TaxNoticeCodes.Margin).Href);
        using (var client = app.ClientAs(admin))
        {
            Assert.Contains("href=\"" + notice.Href + "\"", await client.AssertPageAsync("/tax?period=2026-05"), StringComparison.Ordinal);
            Assert.Contains(open.Number!, await client.AssertPageAsync(notice.Href!), StringComparison.Ordinal);
        }

        // as with a document in another currency: only who says so keeps it
        Assert.Equal("check_open", await CodeAsync(() => app.ReturnsAsync(admin, r => r.FinalizeAsync(May))));
        await app.ReturnsAsync(admin, r => r.FinalizeAsync(May, new VatFinalizeInput(AcceptOpen: true)));

        var gap = Assert.Single((await app.TotalsAsync(admin, In(May))).Missing);
        await app.CloseAsync(admin, gap.Id, 200m);
        var kept = await app.ReturnAsync(admin, May);
        Assert.Equal((168.07m, 31.93m), Of(kept, "81"));
        Assert.Equal((84.03m, 15.97m), Assert.Single(kept.Difference!.Fields) is var field ? (field.Base, field.Tax) : default);
        Assert.DoesNotContain(kept.Notices, n => n.Code == TaxNoticeCodes.Margin);
        var corrected = await app.ReturnsAsync(admin, r => r.FinalizeAsync(May));
        Assert.Equal((1, 252.10m, 47.90m), (corrected.Sequence, Of(corrected, "81").Base, Of(corrected, "81").Tax));
        Assert.Equal((252.10m, 47.90m), await SumsAsync(admin, May));
    }

    [DatabaseFact]
    public async Task What_happens_to_a_sale_without_a_margin_is_missing_in_its_own_month()
    {
        var (company, admin) = await StartAsync();
        var item = await app.SinglePieceAsync(admin, "Nadel", 50m, i => i with { IsUnique = false });
        var draft = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item], d => On(InMay(5))(d) with { Lines = [d.Lines![0] with { Quantity = 2m }] });
        DocumentDto invoice = null!;
        await app.WhileOffAsync(company, ModuleIds.Used, async () => invoice = await app.IssueAsync(admin, draft));
        Assert.Equal((1, 0), await MissingAsync());

        // one of the two comes back in June: something is missing there as well
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        Assert.Equal((1, 1), await MissingAsync());

        // cancelled as a whole both stand in May and are nothing
        var other = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item], On(InMay(6)));
        await app.WhileOffAsync(company, ModuleIds.Used, async () => other = await app.IssueAsync(admin, other));
        Assert.Equal((2, 1), await MissingAsync());
        await app.CancelAsync(admin, other.Id);
        Assert.Equal((1, 1), await MissingAsync());

        async Task<(int, int)> MissingAsync()
        {
            var counts = new List<int>();
            foreach (var period in new[] { May, June })
            {
                var count = (await app.ReturnAsync(admin, period)).Notices.SingleOrDefault(n => n.Code == TaxNoticeCodes.Margin)?.Count ?? 0;
                Assert.Equal(count, (await app.TotalsAsync(admin, In(period))).Missing.Count);
                counts.Add(count);
            }

            return (counts[0], counts[1]);
        }
    }

    [DatabaseFact]
    public async Task Nobody_learns_the_margin_of_a_sale_without_the_right_to_it()
    {
        var (company, admin) = await StartAsync();
        var contact = await app.CustomerAsync(admin);
        for (var day = 1; day <= 3; day++)
        {
            await app.InvoiceOnAsync(admin, contact, InMay(day), 100m);
        }

        DocumentDto[] sold = [await SaleAsync(admin, InMay(4)), await SaleAsync(admin, InMay(5), gross: 300m, cost: 200m)];
        var seller = TestActors.Person(company, TaxModule.Read, TaxModule.Returns, "invoicing.read");
        var insider = TestActors.Person(company, TaxModule.Read, "invoicing.read", UsedRights.Margin);

        await TellsAsync(current: true);
        await app.ReturnsAsync(admin, r => r.FinalizeAsync(May));
        await TellsAsync(current: false);
        await TellsAsync(current: true);

        async Task TellsAsync(bool current)
        {
            Assert.Equal(sold.Select(s => s.Id), (await RowsAsync(insider, 1, 50, current)).Items.Where(r => r.TaxCase == TaxCaseKeys.Margin).Select(r => r.DocumentId));

            // one row for both, with nothing that leads to one of them; the pages still add up to the figure
            var all = await RowsAsync(seller, 1, 50, current);
            Assert.Equal((4, 4), (all.Total, all.Items.Count));
            var row = all.Items[0];
            Assert.Equal((2, Guid.Empty, 252.10m, 47.90m, May.Last), (row.Summed, row.DocumentId, row.Base, row.Tax, row.Date));
            Assert.Equal((null, null, null, null), (row.DocumentNumber, row.DocumentType, row.Partner, row.Href));
            Assert.All(all.Items.Skip(1), r => Assert.Null(r.Summed));
            var pages = new List<VatEntryDto>();
            for (var page = 1; page <= 2; page++)
            {
                pages.AddRange((await RowsAsync(seller, page, 3, current)).Items);
            }

            Assert.Equal(all.Items, pages);
            Assert.Equal((552.10m, 104.90m), (pages.Sum(r => r.Base), pages.Sum(r => r.Tax)));

            using var client = app.ClientAs(seller);
            var json = await client.GetStringAsync(new Uri(TaxApi + "vat-returns/2026-05/fields/81/documents?current=" + (current ? "true" : "false"), UriKind.Relative));
            var html = await client.AssertPageAsync("/tax/Fields?period=2026-05&field=81&current=" + (current ? "true" : "false"));
            Assert.Contains("data-summed=\"2\"", html, StringComparison.Ordinal);
            Assert.All(sold, s => Assert.DoesNotContain(s.Id.ToString("D"), json + html, StringComparison.OrdinalIgnoreCase));
            Assert.All(new[] { "31.93", "31,93", "168.07", "168,07" }, text => Assert.DoesNotContain(text, json + html, StringComparison.Ordinal));
        }

        async Task<PageResult<VatEntryDto>> RowsAsync(BizActor actor, int page, int size, bool current) =>
            (await app.ReturnsAsync(actor, r => r.DocumentsAsync(May, "81", new PageQuery(page, size), current))).Documents;
    }

    [DatabaseFact]
    public async Task A_write_off_lowers_no_margin_and_is_named_when_there_is_tax_in_it()
    {
        var (company, admin) = await StartAsync();
        var lost = await SaleAsync(admin, InMay(4));
        await WriteOffAsync(admin, (await SaleAsync(admin, InMay(5), gross: 100m, cost: 300m)).Id); // no tax in it: nothing to decide
        Assert.DoesNotContain((await app.ReturnAsync(admin, May)).Notices, n => n.Code == TaxNoticeCodes.WriteOff);

        var booked = await WriteOffAsync(admin, lost.Id);
        var may = await app.ReturnAsync(admin, May);
        Assert.Equal((168.07m, 31.93m), Of(may, "81"));
        Assert.Equal((168.07m, 31.93m), await SumsAsync(admin, May));
        Assert.Equal(1, Assert.Single(may.Notices, n => n.Code == TaxNoticeCodes.WriteOff).Count);
        Assert.Equal((TaxCheckCodes.WriteOff, 1), await OpenPointAsync(admin));

        // without the module nobody can tell: both are named
        await app.WhileOffAsync(company, ModuleIds.Used, async () => Assert.Equal(2, Assert.Single((await app.ReturnAsync(admin, May)).Notices, n => n.Code == TaxNoticeCodes.WriteOff).Count));

        // taken back later it is named as that, as every other
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentService>().ReverseAsync(booked.Id, new ReverseInput("Doch bezahlt", new DateOnly(2026, 6, 10))));
        Assert.Equal(1, Assert.Single((await app.ReturnAsync(admin, June)).Notices, n => n.Code == TaxNoticeCodes.WriteOffTakenBack).Count);
    }

    [DatabaseFact]
    public async Task A_small_business_has_no_tax_in_its_margins()
    {
        await using var own = new TaxFactory();
        var company = await own.UsedCompanyAsync(requireVoucher: false);
        var admin = TestActors.Admin(company);

        // the case is offered to no small business, but a person can choose it
        await own.MasterAsync(company, m => m with { SmallBusiness = true });
        await WriteOffAsync(admin, (await SaleAsync(admin, InMay(4), change: Under(449m), on: own)).Id, own);
        var draft = await own.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [await own.SinglePieceAsync(admin, "Dual", 300m)], d => Under(300m)(On(InMay(5))(d)));
        await own.WhileOffAsync(company, ModuleIds.Used, async () =>
        {
            await own.IssueAsync(admin, draft);
            await NothingAsync();
        });
        await NothingAsync();

        // the limit looks at what the customers pay, not at the margin
        Assert.Equal(749m, (await own.StatementsAsync(admin, s => s.SmallBusinessAsync())).CurrentYear!.Turnover);
        Assert.Equal((null, 2), Assert.Single(await own.StatementsAsync(admin, s => s.CaseCountsAsync(May)), c => c.Key == TaxCaseKeys.Margin) is var count ? (count.Percent, count.Documents) : default);

        async Task NothingAsync()
        {
            var may = await own.ReturnAsync(admin, May);
            Assert.Equal(0m, may.OutputTax);
            Assert.All(may.Fields, f => Assert.Equal((0m, 0), (f.Base, f.Documents)));
            Assert.DoesNotContain(may.Notices, n => n.Code is TaxNoticeCodes.Margin or TaxNoticeCodes.UsedOff or TaxNoticeCodes.WriteOff);
            Assert.True((await own.ReturnsAsync(admin, r => r.CheckAsync(May))).Passed);
            Assert.Equal(May, await own.ReturnsAsync(admin, r => r.DuePeriodAsync()));
            Assert.Empty(await DueReturnTests.DueAsync(own, company, admin));
        }
    }

    [DatabaseFact]
    public async Task Who_becomes_a_small_business_still_hands_in_the_tax_in_its_margins()
    {
        await using var own = new TaxFactory();
        var company = await own.UsedCompanyAsync(requireVoucher: false);
        var admin = TestActors.Admin(company);
        await SaleAsync(admin, InMay(4), gross: 100m, cost: 300m, on: own); // no tax in it
        await own.MasterAsync(company, m => m with { SmallBusiness = true });
        Assert.Empty(await DueReturnTests.DueAsync(own, company, admin));

        await own.MasterAsync(company, m => m with { SmallBusiness = false });
        await SaleAsync(admin, InMay(5), on: own);
        await own.MasterAsync(company, m => m with { SmallBusiness = true });
        Assert.Equal(["2026-05"], await DueReturnTests.DueAsync(own, company, admin));
        Assert.Equal((168.07m, 31.93m), Of(await own.ReturnAsync(admin, May), "81"));
    }

    [DatabaseFact]
    public async Task The_statements_know_no_margin()
    {
        var (_, admin) = await StartAsync();
        var business = await app.FrenchAsync(admin);
        var person = await app.FrenchAsync(admin, "Camille Lumi\u00e8re", vatId: null);
        await SaleAsync(admin, InMay(4), change: d => d with { ContactId = business });
        await SaleAsync(admin, InMay(5), change: d => d with { ContactId = person });

        Assert.Equal(63.86m, (await app.ReturnAsync(admin, May)).OutputTax);
        Assert.Empty((await app.StatementsAsync(admin, s => s.RecapitulativeAsync(May))).Rows);
        var oss = await app.StatementsAsync(admin, s => s.OssAsync(2026, 2));
        Assert.Empty(oss.Rows);
        Assert.Equal(0m, oss.CurrentYear.Turnover);
    }

    [DatabaseFact]
    public async Task Without_a_form_the_margin_has_its_own_line()
    {
        await LineAsync("AT", "margin-20", 166.67m, 33.33m);
        await LineAsync("CH", "margin-8.1", 185.01m, 14.99m);
    }

    private async Task LineAsync(string country, string key, decimal net, decimal tax)
    {
        var admin = TestActors.Admin(await app.UsedCompanyAsync(requireVoucher: false, country: country));
        var here = await app.CustomerAsync(admin, c => c with { Country = country });
        await SaleAsync(admin, InMay(4), change: d => Under(449m)(d with { ContactId = here }));

        var may = await app.ReturnAsync(admin, May);
        Assert.False(may.IsOfficial);
        var line = Assert.Single(may.Fields, f => f.Documents > 0);
        Assert.Equal((key, net, tax), (line.Key, line.Base, line.Tax));
        Assert.Equal(tax, may.OutputTax);
        Assert.Equal((net, tax), await SumsAsync(admin, May));
    }

    [DatabaseFact]
    public async Task The_number_of_queries_does_not_grow_with_the_margins()
    {
        var (company, admin) = await StartAsync();
        var item = await app.SinglePieceAsync(admin, "Nadel", 50m, i => i with { IsUnique = false, PurchasePrice = 20m });
        var unknown = await app.SinglePieceAsync(admin, "Riemen", 50m, i => i with { IsUnique = false });

        await FillAsync(1);
        await CountsAsync(); // whatever is read once and remembered
        var few = await CountsAsync();
        await FillAsync(8);
        Assert.Equal(few, await CountsAsync());

        async Task FillAsync(int count)
        {
            var drafts = new List<DocumentDto>();
            for (var i = 0; i < count; i++)
            {
                await WriteOffAsync(admin, (await app.IssueAsync(admin, await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item], On(InMay(5))))).Id);
                drafts.Add(await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [unknown], On(InMay(6))));
            }

            await app.WhileOffAsync(company, ModuleIds.Used, async () =>
            {
                foreach (var draft in drafts)
                {
                    await app.IssueAsync(admin, draft);
                }
            });
        }

        async Task<int[]> CountsAsync()
        {
            var counts = new List<int>();
            app.Queries.Take();
            await app.ReturnAsync(admin, May);
            counts.Add(app.Queries.Take());
            await app.ReturnsAsync(admin, r => r.DocumentsAsync(May, "81"));
            counts.Add(app.Queries.Take());
            await app.ReturnsAsync(admin, r => r.CheckAsync(May));
            counts.Add(app.Queries.Take());
            return [.. counts];
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private async Task<(long Company, BizActor Admin)> StartAsync()
    {
        var company = await app.UsedCompanyAsync(requireVoucher: false);
        return (company, TestActors.Admin(company));
    }

    /// <summary>An issued invoice over a used thing whose price somebody typed, delivered on <paramref name="supply"/>.</summary>
    private async Task<DocumentDto> SaleAsync(
        BizActor actor, DateOnly supply, decimal gross = 449m, decimal cost = 249m, decimal quantity = 1m, DateOnly? dated = null, Func<DocumentInput, DocumentInput>? change = null, TaxFactory? on = null)
    {
        var at = on ?? app;
        var item = await at.SinglePieceAsync(actor, "Thorens TD 160", gross, i => i with { IsUnique = quantity == 1m, PurchasePrice = cost });
        return await at.IssueAsync(actor, await at.SaleDraftAsync(actor, InvoicingDocuments.Invoice, [item], d =>
        {
            var input = On(supply)(d) with { DocumentDate = dated ?? supply, Lines = [d.Lines![0] with { Quantity = quantity }] };
            return change?.Invoke(input) ?? input;
        }));
    }

    /// <summary>The margin scheme chosen by a person, for a price.</summary>
    private static Func<DocumentInput, DocumentInput> Under(decimal price) => d => d with { Lines = [d.Lines![0] with { TaxCase = TaxCaseKeys.Margin, UnitPrice = price }] };

    private static Func<DocumentInput, DocumentInput> On(DateOnly day) => d => d with { DocumentDate = day, SupplyDate = day, SupplyDateTo = null };

    private Task<PaymentDto> WriteOffAsync(BizActor actor, Guid invoice, TaxFactory? on = null) => (on ?? app).AsAsync(actor, async sp =>
    {
        var item = (await sp.GetRequiredService<OpenItemService>().ForDocumentAsync(invoice))!.Item;
        return await sp.GetRequiredService<PaymentService>().WriteOffAsync(item.Id, new WriteOffInput(null, "Insolvenz", InMay(20)));
    });

    private static MarginQuery In(TaxPeriod period) => new(period.First, period.Last);

    /// <summary>What the page of the margins shows for <paramref name="period"/> when nobody chooses a date.</summary>
    private async Task<(decimal Net, decimal Tax)> SumsAsync(BizActor actor, TaxPeriod period) => await app.TotalsAsync(actor, In(period)) is var totals ? (totals.MarginNet, totals.MarginVat) : default;

    private async Task<(string Code, int Count)> OpenPointAsync(BizActor actor) =>
        Assert.Single((await app.ReturnsAsync(actor, r => r.CheckAsync(May))).Points, p => !p.Passed) is var point ? (point.Code, point.Count) : default;
}
