using System.Text;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Numbers;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Tax;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Invoicing.Business;
using MatBiz.Items.Business;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Purchasing.Business;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using MatBiz.Tests.Used;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>What R-07 mended in the document core: the prices of a small business, the rate of a supply period, how a number was counted, and the wording of the tax notes.</summary>
[Collection(TaxCollection.Name)]
public sealed class DocumentCoreTests(TaxFactory app)
{
    private const string Type = InvoicingDocuments.Invoice;
    private static readonly TaxPeriod December = new(2025, TaxPeriodKind.Month, 12);

    // ------------------------------------------------------------------------------------------------------------- prices

    [DatabaseFact]
    public async Task The_customer_of_a_small_business_pays_the_price_of_the_item()
    {
        foreach (var small in new[] { true, false })
        {
            var (company, admin, contact) = await StartAsync(small);
            var player = await ItemAsync(admin, "Plattenspieler", 449m, PriceMode.Gross, 249m);
            foreach (var mode in new[] { PriceMode.Net, PriceMode.Gross })
            {
                var input = await app.InputAsync(admin, Type, contact) with { PriceMode = mode };
                var line = await EditorAsync(admin, e => e.ResolveLineAsync(Type, input, player, 1m));
                Assert.Equal(small || mode == PriceMode.Gross ? 449m : 377.31m, line.UnitPrice);

                var invoice = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(Type, input with { Lines = [line] })));
                Assert.Equal((449m, small ? 0m : 71.69m), (invoice.Totals.Gross, invoice.Totals.Tax));

                // the switch between net and gross gives the price of the other mode
                var other = mode == PriceMode.Net ? PriceMode.Gross : PriceMode.Net;
                var switched = await EditorAsync(admin, e => e.SwitchPriceModeAsync(Type, input with { Lines = [line with { Id = Guid.NewGuid() }] }, other));
                Assert.Equal(small || other == PriceMode.Gross ? 449m : 377.31m, Assert.Single(switched.Input.Lines!).UnitPrice);
            }

            // the margin is that of what the company keeps: (449.00 - 249.00) / 449.00, else / 377.31
            var expected = small ? 44.5m : 34.0m;
            Assert.Equal(expected, (await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().GetAsync(player)))!.Margin);
            Assert.Equal(expected, Assert.Single((await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().ListAsync(new ItemQuery()))).Items).Margin);

            var api = await app.ClientAs(admin).GetJsonAsync<ItemLine>($"/api/apps/v1/items/{player}/line?day=2026-06-15&priceMode=Net");
            Assert.Equal(small ? 449m : 377.31m, api.UnitPrice);
            Assert.NotEqual(0, company);
        }
    }

    [DatabaseFact]
    public async Task Every_mix_of_item_and_document_gives_the_right_price()
    {
        var random = new Random(20261225);
        foreach (var small in new[] { true, false })
        {
            var (_, admin, _) = await StartAsync(small);
            foreach (var itemMode in new[] { PriceMode.Net, PriceMode.Gross })
            {
                foreach (var (rateClass, percent) in new[] { ("standard", 19m), ("reduced", 7m) })
                {
                    var (price, tier) = (random.Next(200, 90_000) / 100m, random.Next(100, 200) / 100m);
                    var item = await ItemAsync(admin, "Artikel", price, itemMode, null, rateClass, tier);
                    foreach (var mode in new[] { PriceMode.Net, PriceMode.Gross })
                    {
                        foreach (var (quantity, own) in new[] { (1m, price), (10m, tier) })
                        {
                            var line = await app.AsAsync(admin, sp => sp.GetRequiredService<IItemReader>().LineAsync(new ItemLineRequest(item, quantity, null, Today, mode)));
                            var expected = small || mode == itemMode ? own
                                : Math.Round(mode == PriceMode.Gross ? own * (100m + percent) / 100m : own * 100m / (100m + percent), 2, MidpointRounding.AwayFromZero);
                            Assert.True(expected == line!.UnitPrice, $"small {small}, item {itemMode}, document {mode}, {rateClass}, {quantity}: {line.UnitPrice} instead of {expected}");
                            Assert.Equal(quantity == 10m, line.FromTier);
                        }
                    }
                }
            }
        }
    }

    [DatabaseFact]
    public async Task A_customer_abroad_pays_what_he_paid_before()
    {
        // the rule is about the company, not about the tax case: the price stays turned at the rate at home
        var (_, admin, _) = await StartAsync();
        var item = await ItemAsync(admin, "Plattenspieler", 449m, PriceMode.Gross);
        var input = await app.InputAsync(admin, Type, await app.FrenchAsync(admin)) with { PriceMode = PriceMode.Net };
        Assert.Equal(TaxCaseKeys.IntraEuSupply, input.TaxCase);
        Assert.Equal(377.31m, (await EditorAsync(admin, e => e.ResolveLineAsync(Type, input, item, 1m))).UnitPrice);
        Assert.Equal(377.31m, (await EditorAsync(admin, e => e.ResolveLineAsync(Type, input with { TaxCase = TaxCaseKeys.Exempt }, item, 1m))).UnitPrice);
    }

    // ------------------------------------------------------------------------------------------------------------- the rate of a period

    private static readonly DateOnly First = new(2026, 12, 16);
    private static readonly DateOnly Last = new(2027, 1, 15);

    [DatabaseFact]
    public async Task A_supply_period_takes_the_rate_of_its_last_day()
    {
        var (_, admin, contact) = await StartAsync();
        var rate = await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("DE", "standard", 20m, new DateOnly(2027, 1, 1))));
        Task<DocumentDto> PeriodAsync(DateOnly from, DateOnly to, string rateClass = "standard") =>
            app.DraftOnAsync(admin, contact, from, 1000m, First, d => d with { SupplyDateTo = to }, rateClass);

        var draft = await PeriodAsync(First, Last);
        Assert.Equal((200m, 20m), (draft.Totals.Tax, draft.Lines[0].TaxPercent));
        var notice = Assert.Single(draft.Problems, p => p.Code == "supply_rate_changes");
        Assert.Equal((false, null, "Der Steuersatz \u00e4ndert sich im Leistungszeitraum, es gilt der vom letzten Tag."), (notice.Blocking, notice.LineId, notice.Text));

        // the page of the line offers the same rate
        var page = await app.ClientAs(admin).GetStringAsync(new Uri($"/invoicing/Invoices/Line?id={draft.Id}&line={draft.Lines[0].Id}", UriKind.Relative));
        Assert.Contains("20\u00a0%", System.Net.WebUtility.HtmlDecode(page), StringComparison.Ordinal);
        Assert.DoesNotContain("19\u00a0%", System.Net.WebUtility.HtmlDecode(page), StringComparison.Ordinal);

        // no notice where nothing changes: another class, a period on one side of the border
        Assert.DoesNotContain((await PeriodAsync(First, Last, "reduced")).Problems, p => p.Code == "supply_rate_changes");
        var december = await PeriodAsync(First, new DateOnly(2026, 12, 31));
        Assert.Equal(190m, december.Totals.Tax);
        Assert.DoesNotContain(december.Problems, p => p.Code == "supply_rate_changes");

        // issued and taken back: the rate is that of the original, whatever became of the rates
        var invoice = await app.IssueAsync(admin, draft);
        Assert.Equal((200m, First, Last), (invoice.Totals.Tax, invoice.SupplyDate, invoice.SupplyDateTo));
        await app.SettingsAsync(admin, async s =>
        {
            await s.DeleteRateAsync(rate.Id!.Value);
            return true;
        });
        await app.CancelAsync(admin, invoice.Id);
        var credit = Assert.Single(await app.CreditNotesAsync(admin, invoice.Id));
        Assert.Equal((-200m, -1200m), (credit.Totals.Tax, credit.Totals.Gross));
        Assert.DoesNotContain(credit.Problems, p => p.Code == "supply_rate_changes");
    }

    [DatabaseFact]
    public async Task The_price_of_an_item_is_turned_at_the_rate_of_the_line()
    {
        var (_, admin, contact) = await StartAsync();
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("DE", "standard", 20m, new DateOnly(2027, 1, 1))));
        var item = await ItemAsync(admin, "Wartung", 120m, PriceMode.Gross);
        var input = await app.InputAsync(admin, Type, contact) with { PriceMode = PriceMode.Net, DocumentDate = First, SupplyDate = First, SupplyDateTo = Last };
        var line = await EditorAsync(admin, e => e.ResolveLineAsync(Type, input, item, 1m)) with { Id = Guid.NewGuid() };
        Assert.Equal(100m, line.UnitPrice);
        Assert.Equal(120m, (await app.DocsAsync(admin, d => d.CalculateAsync(Type, input with { Lines = [line] }))).Totals.Gross);

        // the period ends earlier: the price follows its rate, a typed one stays
        var typed = line with { Id = Guid.NewGuid(), UnitPrice = 99m };
        var before = input with { Lines = [line, typed] };
        var followed = await EditorAsync(admin, e => e.FollowPricesAsync(Type, before, before with { SupplyDateTo = new DateOnly(2026, 12, 31) }));
        Assert.Equal([100.84m, 99m], followed.Input.Lines!.Select(l => l.UnitPrice));
        Assert.Equal([line.Id!.Value], followed.Changed);
    }

    [DatabaseFact]
    public async Task A_period_with_an_end_alone_begins_on_the_date_of_the_draft()
    {
        var (_, admin, contact) = await StartAsync();
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("DE", "standard", 20m, new DateOnly(2027, 1, 1))));
        Task<DocumentDto> DraftAsync(DateOnly? to) => app.DraftOnAsync(admin, contact, First, 1000m, First, d => d with { SupplyDate = null, SupplyDateTo = to });
        var draft = await DraftAsync(Last);
        Assert.Equal((null, Last, 200m), (draft.SupplyDate, draft.SupplyDateTo, draft.Totals.Tax));
        Assert.Single(draft.Problems, p => p.Code == "supply_rate_changes");

        var plain = await DraftAsync(null);
        Assert.Equal(190m, plain.Totals.Tax);
        Assert.DoesNotContain(plain.Problems, p => p.Code == "supply_rate_changes");

        // the issue writes the beginning that the draft was judged by
        var issued = await app.IssueAsync(admin, draft);
        Assert.Equal((First, Last, 200m), (issued.SupplyDate, issued.SupplyDateTo, issued.Totals.Tax));
    }

    [DatabaseFact]
    public async Task Delivery_notes_from_both_sides_of_a_change_of_rate_make_no_common_invoice()
    {
        var (_, admin, _) = await StartAsync();
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("DE", "standard", 20m, new DateOnly(2026, 6, 10))));
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 1m, 1000m), Line("Buch", 1m, 100m) with { RateClass = "reduced" });
        var speaker = await ShipAsync(new DateOnly(2026, 6, 5), 1m, 0m);
        var book = await ShipAsync(new DateOnly(2026, 6, 12), 0m, 1m);

        // the speaker of 5 June has 19 %, a common invoice would be worked out for 12 June with 20 %
        foreach (var both in new[] { new[] { speaker, book }, [book, speaker] })
        {
            Assert.Equal("sources_differ", await CodeAsync(() => BillAsync(both)));
        }

        Assert.Equal((190m, 7m), ((await BillAsync(speaker)).Totals.Tax, (await BillAsync(book)).Totals.Tax));

        async Task<Guid> ShipAsync(DateOnly day, params decimal[] quantities)
        {
            var packed = await app.PackAsync(admin, order, quantities);
            packed = await app.DeliveriesAsync(admin, d => d.UpdateAsync(packed.Id, new DeliveryInput { DeliveryDate = day }, packed.Revision));
            return (await app.DeliveriesAsync(admin, d => d.IssueAsync(packed.Id, packed.Revision))).Id;
        }

        Task<DocumentDto> BillAsync(params Guid[] deliveries) => app.AsAsync(admin, sp => sp.GetRequiredService<DeliveryInvoicing>().CreateAsync(deliveries));
    }

    /// <summary>119.00 gross at 19 % of the day of supply is 100.00 on the invoice; its copy of today has 20 % and so 99.17, or the customer pays 120.00.</summary>
    [DatabaseFact]
    public async Task The_prices_of_a_copy_follow_from_the_day_of_supply_of_its_original()
    {
        var (_, admin, contact) = await StartAsync();
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("DE", "standard", 20m, new DateOnly(2026, 6, 10))));
        var item = await ItemAsync(admin, "Kabel", 119m, PriceMode.Gross);
        var supplied = new DateOnly(2026, 6, 5);
        using var client = app.ClientAs(admin);

        // dated between the change and today, or today like its copy; a day of supply or the last one of a period
        foreach (var (dated, from, to) in new (DateOnly, DateOnly, DateOnly?)[] { (new(2026, 6, 12), supplied, null), (Today, supplied, null), (new(2026, 6, 12), new(2026, 6, 1), supplied) })
        {
            var input = await app.InputAsync(admin, Type, contact) with { PriceMode = PriceMode.Net, DocumentDate = dated, SupplyDate = from, SupplyDateTo = to };
            var line = await EditorAsync(admin, e => e.ResolveLineAsync(Type, input, item, 1m));
            var original = await app.IssueAsync(admin, await app.DocsAsync(admin, d => d.CreateAsync(Type, input with { Lines = [line] })));
            Assert.Equal((100m, 119m), (original.Lines[0].UnitPrice, original.Totals.Gross));

            var url = "/invoicing/Invoices/Edit?copyOf=" + original.Id;
            var fields = EditorForms.FormOf(await client.GetStringAsync(new Uri(url, UriKind.Relative)));
            using var saved = await client.PostFormAsync(url, fields, "/invoicing/Invoices/Edit?handler=Save");
            var copy = await app.GetAsync(admin, EditorForms.IdOf(saved));
            Assert.Equal((Today, null, 99.17m, 119m), (copy.DocumentDate, copy.SupplyDate, copy.Lines[0].UnitPrice, copy.Totals.Gross));

            var other = await app.CustomerAsync(admin);
            var prepared = await EditorAsync(admin, e => e.PrepareAsync(Type, new PrepareInput(other, null, original.Id)));
            Assert.Equal((other, 99.17m), (prepared.ContactId!.Value, Assert.Single(prepared.Lines!).UnitPrice));
        }
    }

    [DatabaseFact]
    public async Task A_document_without_a_day_of_supply_turns_prices_at_its_own_date()
    {
        var (_, admin, contact) = await StartAsync();
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("DE", "standard", 20m, new DateOnly(2027, 1, 1))));
        var item = await ItemAsync(admin, "Wartung", 119m, PriceMode.Gross);
        var input = await app.InputAsync(admin, SalesDocuments.Order, contact) with { PriceMode = PriceMode.Net, DocumentDate = First, SupplyDate = Last };
        var line = await EditorAsync(admin, e => e.ResolveLineAsync(SalesDocuments.Order, input, item, 1m));
        Assert.Equal(100m, line.UnitPrice);
        Assert.Equal(119m, (await app.DocsAsync(admin, d => d.CalculateAsync(SalesDocuments.Order, input with { Lines = [line] }))).Totals.Gross);
    }

    [Fact]
    public void An_invoice_that_comes_in_is_read_with_the_rate_of_its_last_day()
    {
        var profile = TaxProfiles.Germany.WithOwn(rates: [new TaxRate("DE", "standard", 20m, new DateOnly(2027, 1, 1), null)]);
        var read = new ReadInvoiceDto
        {
            Source = "test", InvoiceDate = First, SupplyDate = First, SupplyDateTo = Last, Currency = "EUR",
            Lines = [new ReadLineDto { Name = "Wartung", Quantity = 1m, UnitPrice = 1000m, Net = 1000m, TaxCategory = "S", TaxPercent = 20m }],
        };
        DocumentLineInput LineOf(ReadInvoiceDto paper) => Assert.Single(InvoiceMapping.Onto(new DocumentInput(), paper, profile, false, new Dictionary<int, PaperItem>(), "de").Lines!);
        Assert.Equal((TaxCaseKeys.Input, "standard"), (LineOf(read).TaxCase, LineOf(read).RateClass));
        Assert.NotEqual(TaxCaseKeys.Input, LineOf(read with { SupplyDateTo = null }).TaxCase);
    }

    [DatabaseFact]
    public async Task The_margin_of_a_used_piece_is_booked_at_the_rate_of_the_last_day()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        await app.SettingsAsync(admin, s => s.SaveRateAsync(new RateInput("DE", "standard", 20m, new DateOnly(2026, 6, 10))));
        var piece = await app.BoughtAsync(admin);
        await app.IssueAsync(admin, await app.SaleDraftAsync(admin, Type, [piece], d => d with { SupplyDate = new DateOnly(2026, 6, 5), SupplyDateTo = Today }));
        var entry = Assert.Single(await app.EntriesAsync(admin));
        Assert.Equal((20m, Today), (entry.RatePercent, entry.SupplyDate));
    }

    // ------------------------------------------------------------------------------------------------------------- numbers

    [DatabaseFact]
    public async Task A_pattern_that_changes_makes_no_gap()
    {
        // a counter per month, then one per year: the last numbers of the months look like high numbers of the year
        var (_, admin, contact) = await StartAsync();
        await PatternAsync(admin, "RE-{YYYY}-{MM}{NNN}");
        foreach (var day in new[] { new DateOnly(2025, 11, 1), new DateOnly(2025, 11, 2), new DateOnly(2025, 11, 3), new DateOnly(2025, 12, 1) })
        {
            await app.InvoiceOnAsync(admin, contact, day, 10m);
        }

        await PatternAsync(admin, "RE-{YYYY}-{NNNN}");
        var last = new List<DocumentDto>();
        for (var i = 2; i <= 4; i++)
        {
            last.Add(await app.InvoiceOnAsync(admin, contact, new DateOnly(2025, 12, i), 10m));
        }

        Assert.Equal(["RE-2025-0001", "RE-2025-0002", "RE-2025-0003"], last.Select(d => d.Number));
        Assert.Empty(await GapsAsync(admin, December));

        // one of them is gone: that is told
        await SqlAsync(admin, "\"NumberCounter\" = 4, \"Number\" = 'RE-2025-0004'", last[2].Id);
        Assert.Equal(["RE-2025-0003"], await GapsAsync(admin, December));

        // documents from before have no counter: today's rule, right or wrong, and nothing between them and the new ones
        await SqlAsync(admin, "\"NumberCounter\" = NULL, \"NumberPeriod\" = NULL");
        Assert.Equal(["RE-2025-0003", "RE-2025-11004 \u2013 RE-2025-12000"], (await GapsAsync(admin, December)).Order(StringComparer.Ordinal));
    }

    [DatabaseFact]
    public async Task A_pattern_that_comes_back_makes_no_gap_and_a_real_one_is_told()
    {
        var (_, admin, contact) = await StartAsync();
        var numbers = new List<DocumentDto>();
        foreach (var pattern in new[] { "RE-{YYYY}-{NNNN}", "R{YYYY}/{NNN}", "RE-{YYYY}-{NNNN}" })
        {
            await PatternAsync(admin, pattern);
            numbers.Add(await app.InvoiceOnAsync(admin, contact, InMay(numbers.Count + 1), 10m));
            numbers.Add(await app.InvoiceOnAsync(admin, contact, InMay(numbers.Count + 1), 10m));
        }

        Assert.Equal(["RE-2026-0001", "RE-2026-0002", "R2026/003", "R2026/004", "RE-2026-0005", "RE-2026-0006"], numbers.Select(d => d.Number));
        Assert.Empty(await GapsAsync(admin, May));

        var stored = await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<Document>().AsNoTracking().Where(d => d.TypeId == Type && d.CompanyId == admin.CompanyId)
            .OrderBy(d => d.NumberCounter).Select(d => new { d.NumberRange, d.NumberCounter, d.NumberPeriod }).ToListAsync());
        Assert.Equal(Enumerable.Range(1, 6).Select(i => (Type, (long?)i, "2026")), stored.Select(d => (d.NumberRange!, d.NumberCounter, d.NumberPeriod!)));

        // the third one is from before: nothing is told across the border, the one missing behind it is
        await SqlAsync(admin, "\"NumberCounter\" = NULL, \"NumberPeriod\" = NULL", numbers[2].Id);
        await SqlAsync(admin, "\"NumberCounter\" = 7, \"Number\" = 'RE-2026-0007'", numbers[5].Id);
        Assert.Equal(["RE-2026-0006"], await GapsAsync(admin, May));
    }

    // ------------------------------------------------------------------------------------------------------------- notes

    [DatabaseFact]
    public async Task A_document_keeps_the_words_of_its_notes_without_the_module_that_wrote_them()
    {
        const string Words = "Eigene Worte zur Steuerschuld";
        var (company, admin, contact) = await StartAsync();
        var first = await app.SettingsAsync(admin, s => s.SaveCaseAsync(TaxCaseKeys.ReverseCharge, new CaseSettingInput(NoteDe: Words)));
        var invoices = new List<DocumentDto>();
        for (var day = 1; day <= 3; day++)
        {
            invoices.Add(await app.InvoiceOnAsync(admin, contact, InMay(day), 100m, change: Case(TaxCaseKeys.ReverseCharge)));
        }

        var note = Assert.Single(invoices[0].Notes);
        Assert.Equal((Words, TaxCaseKeys.ReverseCharge), (note.Text, Assert.Single(note.TaxCases)));
        await app.WhileOffAsync(company, ModuleIds.Tax, async () =>
        {
            Assert.Equal(Words, Assert.Single((await app.GetAsync(admin, invoices[0].Id)).Notes).Text);
            var client = app.ClientAs(admin);
            Assert.Contains(Words, await client.GetStringAsync(new Uri("/invoicing/Invoices/Details?id=" + invoices[0].Id, UriKind.Relative)), StringComparison.Ordinal);
            var json = await client.GetStringAsync(new Uri(Api + "invoices/" + invoices[0].Id, UriKind.Relative));
            Assert.Contains(Words, json, StringComparison.Ordinal);

            // what takes it back says the same, on the page and on its own paper, whole or in part
            await app.CancelAsync(admin, invoices[0].Id);
            var credit = Assert.Single(await app.CreditNotesAsync(admin, invoices[0].Id));
            Assert.Equal(Words, Assert.Single(credit.Notes).Text);
            Assert.Contains(Words, await app.PaperAsync(admin, credit.Id), StringComparison.Ordinal);
            var part = await app.IssueAsync(admin, await app.CreditAsync(admin, invoices[1], 0.5m));
            Assert.Equal(Words, Assert.Single(part.Notes).Text);
            Assert.True((await app.DocsAsync(admin, d => d.VerifyAsync(part.Id))).IsValid);
        });

        // the company words it anew: the credit note says what its invoice said, a new invoice the new words
        await app.SettingsAsync(admin, s => s.SaveCaseAsync(TaxCaseKeys.ReverseCharge, new CaseSettingInput(NoteDe: "Ganz andere Worte"), first.Revision));
        await app.CancelAsync(admin, invoices[2].Id);
        Assert.Equal(Words, Assert.Single(Assert.Single(await app.CreditNotesAsync(admin, invoices[2].Id)).Notes).Text);
        Assert.Equal("Ganz andere Worte", Assert.Single((await app.InvoiceOnAsync(admin, contact, InMay(9), 100m, change: Case(TaxCaseKeys.ReverseCharge))).Notes).Text);
    }

    [DatabaseFact]
    public async Task The_e_invoice_of_a_credit_note_says_what_its_invoice_said()
    {
        const string Words = "Eigene Worte zur Lieferung";
        var (company, admin, _) = await StartAsync();
        await app.SettingsAsync(admin, s => s.SaveCaseAsync(TaxCaseKeys.IntraEuSupply, new CaseSettingInput(NoteDe: Words)));
        var invoice = await app.InvoiceOnAsync(admin, await app.FrenchAsync(admin), InMay(4), 100m, change: d => d with { TaxCase = TaxCaseKeys.IntraEuSupply, EInvoiceFormat = EInvoiceFormat.Zugferd });
        Assert.Contains(Words, await XmlAsync(admin, invoice.Id), StringComparison.Ordinal);
        await app.WhileOffAsync(company, ModuleIds.Tax, async () =>
        {
            await app.CancelAsync(admin, invoice.Id);
            var credit = Assert.Single(await app.CreditNotesAsync(admin, invoice.Id));
            Assert.Contains(Words, await XmlAsync(admin, credit.Id), StringComparison.Ordinal);
        });
    }

    [DatabaseFact]
    public async Task A_document_from_before_still_verifies_and_what_is_stored_now_is_secured()
    {
        var (_, admin, contact) = await StartAsync();
        var old = await app.InvoiceOnAsync(admin, contact, InMay(4), 100m, change: Case(TaxCaseKeys.ReverseCharge));
        var now = await app.InvoiceOnAsync(admin, contact, InMay(5), 100m, change: Case(TaxCaseKeys.ReverseCharge));
        async Task<bool> IsValidAsync(DocumentDto document) => (await app.DocsAsync(admin, d => d.VerifyAsync(document.Id))).IsValid;

        // as it was before the columns: empty, and the hash of the rest
        var hash = await app.AsAsync(admin, async sp =>
        {
            var document = await sp.GetRequiredService<KernelDbContext>().Set<Document>().AsNoTracking().Include(d => d.Lines).SingleAsync(d => d.AppId == old.Id);
            Assert.NotNull(document.TaxNotes);
            (document.NumberCounter, document.NumberPeriod, document.TaxNotes) = (null, null, null);
            return DocumentHash.Compute(await ((DocumentService)sp.GetRequiredService<IDocuments>()).HashContentAsync(document, default));
        });
        Assert.NotEqual(old.ContentHash, hash);
        await SqlAsync(admin, $"\"NumberCounter\" = NULL, \"NumberPeriod\" = NULL, \"TaxNotes\" = NULL, \"ContentHash\" = '{hash}'", old.Id);
        Assert.True(await IsValidAsync(old));
        Assert.Contains("Steuerschuldnerschaft", Assert.Single((await app.GetAsync(admin, old.Id)).Notes).Text, StringComparison.Ordinal);
        Assert.True((await app.CancelAsync(admin, old.Id)).Id == old.Id && await IsValidAsync(old));

        // each of the three belongs to what is fixed now
        Assert.True(await IsValidAsync(now));
        foreach (var (change, back) in new[]
        {
            ("\"TaxNotes\" = replace(\"TaxNotes\"::text, 'Steuer', 'Dampfer')::jsonb", "\"TaxNotes\" = replace(\"TaxNotes\"::text, 'Dampfer', 'Steuer')::jsonb"),
            ("\"NumberCounter\" = \"NumberCounter\" + 1", "\"NumberCounter\" = \"NumberCounter\" - 1"),
            ("\"NumberPeriod\" = '2025'", "\"NumberPeriod\" = '2026'"),
        })
        {
            await SqlAsync(admin, change, now.Id);
            Assert.False(await IsValidAsync(now), change);
            await SqlAsync(admin, back, now.Id);
            Assert.True(await IsValidAsync(now), back);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private Task<T> EditorAsync<T>(BizActor actor, Func<IDocumentEditor, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<IDocumentEditor>()));

    private Task<Guid> ItemAsync(BizActor actor, string name, decimal price, PriceMode mode, decimal? cost = null, string rateClass = "standard", decimal? fromTen = null) => app.AsAsync(actor, async sp =>
    {
        var item = await sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = name, SalesPrice = price, PriceMode = mode, PurchasePrice = cost, RateClass = rateClass });
        if (fromTen is { } tier)
        {
            await sp.GetRequiredService<ItemPriceService>().AddAsync(item.Id, new ItemPriceInput(10m, tier));
        }

        return item.Id;
    });

    private Task PatternAsync(BizActor actor, string pattern) => app.AsAsync(actor, async sp =>
    {
        var ranges = sp.GetRequiredService<NumberRangeService>();
        var range = (await ranges.ListAsync()).Single(r => r.Key == Type);
        return await ranges.SaveAsync(range.Key, new NumberRangeInput(pattern), range.Revision);
    });

    [DatabaseFact]
    public async Task A_client_hears_whether_the_company_is_a_small_business()
    {
        foreach (var small in new[] { true, false })
        {
            var (_, admin, _) = await StartAsync(small);
            using var client = app.ClientAs(admin);
            var me = await client.GetJsonAsync<MeDto>("/api/apps/v1/me");
            Assert.Equal(small, me.Company!.SmallBusiness);
        }
    }

    /// <summary>The gaps the check of <paramref name="period"/> names.</summary>
    private async Task<List<string>> GapsAsync(BizActor actor, TaxPeriod period) =>
        [.. (await app.ReturnsAsync(actor, r => r.CheckAsync(period))).Points.Single(p => p.Code == TaxCheckCodes.Numbers).Items.Select(i => i.Text)];

    /// <summary>Changes invoices of the company behind MatBiz's back.</summary>
    private Task SqlAsync(BizActor actor, string set, Guid? id = null)
    {
        var sql = "UPDATE kernel.\"Document\" SET " + set + " WHERE \"TypeId\" = {0} AND \"CompanyId\" = {1}" + (id is { } one ? " AND \"AppId\" = '" + one + "'" : string.Empty);
        return app.AsAsync(actor, sp => sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlRawAsync(sql, Type, actor.CompanyId!.Value));
    }

    private Task<string> XmlAsync(BizActor actor, Guid id) => app.AsAsync(actor, async sp => Encoding.UTF8.GetString((await sp.GetRequiredService<IDocumentOutput>().XmlAsync(id)).Content));

    private async Task<(long Company, BizActor Admin, Guid Contact)> StartAsync(bool small = false)
    {
        var company = await app.CompanyAsync("Kern");
        if (small)
        {
            await app.MasterAsync(company, c => c with { SmallBusiness = true });
        }

        var admin = TestActors.Admin(company);
        return (company, admin, await app.CustomerAsync(admin));
    }
}
