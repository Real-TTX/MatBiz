using System.Globalization;
using System.Text;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Invoicing;

/// <summary>Draft, issue, the invoice from an order, credit note and cancellation (with the two tests of generation 2's <c>InvoicingTests</c>).</summary>
[Collection(InvoicingCollection.Name)]
public sealed class InvoicingTests(InvoicingFactory app)
{
    [DatabaseFact]
    public async Task An_order_becomes_an_invoice_with_two_rates_and_never_changes_after_the_issue()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 40m), Line("Fachbuch", 1m, 20m, rate: "reduced"));

        var draft = await app.PartAsync(admin, order);
        Assert.Equal((420m, 497.40m, (string?)null, InvoiceStates.Draft), (draft.Totals.Net, draft.Totals.Gross, draft.Number, draft.State));

        // the draft holds the order: there is nothing left for a second one
        Assert.Equal("quantity_exceeds_open", await CodeAsync(() => app.PartAsync(admin, order, 1m)));

        var issued = await app.IssueAsync(admin, draft);
        Assert.Equal(("RE-2026-0001", InvoiceStates.Issued, Today, Today.AddDays(14)), (issued.Number, issued.State, issued.DocumentDate, issued.DueDate));
        Assert.Equal((497.40m, 497.40m), ((await app.BalanceAsync(admin, issued.Id)).Payable, (await app.BalanceAsync(admin, issued.Id)).Open));

        // fixed: no change, no deletion
        Assert.Equal("document_issued", await CodeAsync(() => app.DocsAsync(admin, d => d.UpdateAsync(issued.Id, DocumentInputs.From(issued) with { Subject = "Anders" }, issued.Revision))));
        Assert.Equal("document_issued", await CodeAsync(() => app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(issued.Id, issued.Revision);
            return true;
        })));
        Assert.True((await app.DocsAsync(admin, d => d.VerifyAsync(issued.Id))).IsValid);
    }

    [DatabaseFact]
    public async Task Numbers_are_given_at_the_issue_and_a_cancellation_is_a_credit_note_of_its_own()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var first = await app.DraftAsync(admin, Line("Montage", 5m, 100m));
        var second = await app.DraftAsync(admin, Line("Montage", 5m, 100m));
        Assert.Equal((null, null), (first.Number, second.Number));
        Assert.Equal("RE-2026-0001", (await app.IssueAsync(admin, second)).Number);
        first = await app.IssueAsync(admin, first);
        Assert.Equal("RE-2026-0002", first.Number);

        var cancelled = await app.ActAsync(admin, first, InvoiceActions.Cancel, "Falscher Kunde");
        Assert.Equal((InvoiceStates.Cancelled, DocumentPhase.Cancelled, "Falscher Kunde"), (cancelled.State, cancelled.Phase, cancelled.StateReason));
        var credit = Assert.Single(await app.CreditNotesAsync(admin, first.Id));
        Assert.Equal(
            ("GS-2026-0001", InvoicingDocuments.CreditNote, DocumentKind.Cancellation, InvoiceStates.Issued, -595m),
            (credit.Number, credit.TypeId, credit.Kind, credit.State, credit.Totals.Gross));
        Assert.Equal((0m, -595m), ((await app.BalanceAsync(admin, first.Id)).Open, (await app.BalanceAsync(admin, first.Id)).Credited));

        // an issued credit note is final, a cancelled invoice too
        Assert.Empty(credit.Actions);
        Assert.Empty(cancelled.Actions);
        Assert.Equal("action_not_allowed", await CodeAsync(() => app.ActAsync(admin, credit, InvoiceActions.Cancel, "x")));
        Assert.Equal("action_not_allowed", await CodeAsync(() => app.ActAsync(admin, cancelled, InvoiceActions.Cancel, "x")));

        // the credit note comes first, then the invoice that is cancelled by it
        var events = await app.EventsAsync(company);
        Assert.Equal([InvoicingEvents.InvoiceIssued, InvoicingEvents.InvoiceIssued, InvoicingEvents.CreditNoteIssued, InvoicingEvents.InvoiceCancelled], events.Select(e => e.Type));
        Assert.Equal((first.Id, first.Number, first.DocumentDate, -595m), (events[2].Event.CounterOfAppId!.Value, events[2].Event.CounterOfNumber, events[2].Event.CounterOfDate!.Value, events[2].Event.Payable));
        Assert.All(new[] { events[0], events[1], events[3] }, e => Assert.Null(e.Event.CounterOfDate));
        Assert.Equal((credit.Id, credit.Number, "Falscher Kunde", 595m), (events[3].Event.CounterAppId!.Value, events[3].Event.CounterNumber, events[3].Event.Reason, events[3].Event.Payable));
    }

    [DatabaseFact]
    public async Task An_empty_draft_is_not_issued()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin));
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input));
        Assert.Contains(draft.Problems, p => p is { Code: "lines_missing", Blocking: true });
        Assert.NotNull(await CodeAsync(() => app.IssueAsync(admin, draft)));

        // a line of text alone is nothing to pay either; the number was never drawn
        draft = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Lines = [new DocumentLineInput { Kind = DocumentLineKind.Text, Name = "Hinweis" }] }, draft.Revision));
        Assert.NotNull(await CodeAsync(() => app.IssueAsync(admin, draft)));
        Assert.Equal(InvoiceStates.Draft, (await app.GetAsync(admin, draft.Id)).State);
        Assert.Equal("RE-2026-0001", (await app.InvoiceAsync(admin)).Number);
    }

    [DatabaseFact]
    public async Task An_order_is_invoiced_in_parts_and_never_more_than_ordered()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 40m), Line("Montage", 4m, 85m));
        var part = await app.IssueAsync(admin, await app.PartAsync(admin, order, 6m, 1m));
        Assert.Equal((240m + 85m, 2), (part.Totals.Net, part.Lines.Count));

        Assert.Equal("quantity_exceeds_open", await CodeAsync(() => app.PartAsync(admin, order, 5m)));
        var rest = await app.PartAsync(admin, order);
        Assert.Equal([4m, 3m], rest.Lines.Select(l => l.Quantity));

        // more typed over by hand is a problem of the draft and stops the issue
        var typed = await app.DocsAsync(admin, d => d.UpdateAsync(
            rest.Id, DocumentInputs.From(rest) with { Lines = [.. DocumentInputs.From(rest).Lines.Select((l, i) => i == 0 ? l with { Quantity = 5m } : l)] }, rest.Revision));
        Assert.Contains(typed.Problems, p => p is { Code: "quantity_exceeds_open", Blocking: true });
        Assert.NotNull(await CodeAsync(() => app.IssueAsync(admin, typed)));

        var fixedAgain = await app.DocsAsync(admin, d => d.UpdateAsync(rest.Id, DocumentInputs.From(rest), typed.Revision));
        await app.IssueAsync(admin, fixedAgain);
        Assert.All(await app.DocsAsync(admin, d => d.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice)), l => Assert.Equal((0m, l.Quantity), (l.Open, l.Taken)));
        Assert.Equal("quantity_exceeds_open", await CodeAsync(() => app.PartAsync(admin, order, 1m)));

        // the chain shows the order at both and both at the order
        var chain = await app.DocsAsync(admin, d => d.ChainAsync(order.Id));
        Assert.Equal([part.Id, rest.Id], chain.Successors.OrderBy(s => s.Number, StringComparer.Ordinal).Select(s => s.Id));
        Assert.Equal(order.Id, Assert.Single((await app.DocsAsync(admin, d => d.ChainAsync(part.Id))).Predecessors).Id);
    }

    [DatabaseFact]
    public async Task A_cancelled_invoice_frees_its_order_lines_again()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 40m));
        var part = await app.IssueAsync(admin, await app.PartAsync(admin, order, 6m));
        await app.CancelAsync(admin, part.Id);

        Assert.Equal(10m, Assert.Single(await app.DocsAsync(admin, d => d.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice))).Open);
        var again = await app.IssueAsync(admin, await app.PartAsync(admin, order));
        Assert.Equal((400m, "RE-2026-0002"), (again.Totals.Net, again.Number));

        // a credit note over a part frees exactly that part
        await app.IssueAsync(admin, await app.CreditAsync(admin, again, 3m));
        Assert.Equal(3m, Assert.Single(await app.DocsAsync(admin, d => d.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice))).Open);
    }

    [DatabaseFact]
    public async Task A_partial_credit_note_never_exceeds_what_was_invoiced()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin, Line("Lautsprecher", 10m, 40m), Line("Montage", 2m, 85m));
        Assert.Equal("quantity_exceeds_open", await CodeAsync(() => app.CreditAsync(admin, invoice, 11m)));

        // a draft holds its pieces, the balance does not move before the issue
        var draft = await app.CreditAsync(admin, invoice, 4m);
        Assert.Equal((DocumentKind.Correction, null, -190.40m), (draft.Kind, draft.Number, draft.Totals.Gross));
        Assert.Equal("quantity_exceeds_open", await CodeAsync(() => app.CreditAsync(admin, invoice, 7m)));
        Assert.Equal(678.30m, (await app.BalanceAsync(admin, invoice.Id)).Open);

        // more typed over by hand is stopped at the issue
        var typed = await app.DocsAsync(admin, d => d.UpdateAsync(
            draft.Id, DocumentInputs.From(draft) with { Lines = [.. DocumentInputs.From(draft).Lines.Select(l => l with { Quantity = -11m })] }, draft.Revision));
        Assert.Contains(typed.Problems, p => p is { Code: "quantity_exceeds_open", Blocking: true });
        Assert.NotNull(await CodeAsync(() => app.IssueAsync(admin, typed)));
        draft = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft), typed.Revision));

        var credit = await app.IssueAsync(admin, draft);
        Assert.Equal(("GS-2026-0001", InvoiceStates.Issued), (credit.Number, credit.State));
        Assert.Empty(credit.Actions);
        var balance = await app.BalanceAsync(admin, invoice.Id);
        Assert.Equal((678.30m, -190.40m, 487.90m), (balance.Payable, balance.Credited, balance.Open));
        Assert.Equal(InvoiceStates.Issued, (await app.GetAsync(admin, invoice.Id)).State);
        Assert.Equal(credit.Id, Assert.Single((await app.DocsAsync(admin, d => d.ChainAsync(invoice.Id))).Counters).Id);

        // the cancellation takes back what is left, not everything again
        var cancelled = await app.CancelAsync(admin, invoice.Id);
        Assert.Equal(InvoiceStates.Cancelled, cancelled.State);
        var rest = (await app.CreditNotesAsync(admin, invoice.Id))[^1];
        Assert.Equal((-487.90m, DocumentKind.Cancellation), (rest.Totals.Gross, rest.Kind));
        Assert.Equal([-6m, -2m], rest.Lines.Select(l => l.Quantity));
        Assert.Equal((0m, -678.30m), ((await app.BalanceAsync(admin, invoice.Id)).Open, (await app.BalanceAsync(admin, invoice.Id)).Credited));
        Assert.Equal(0m, (await app.EventsAsync(company)).Where(e => e.Type is InvoicingEvents.InvoiceIssued or InvoicingEvents.CreditNoteIssued).Sum(e => e.Event.Gross));
    }

    [DatabaseFact]
    public async Task Credit_notes_over_everything_cancel_the_invoice()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin, Line("Lautsprecher", 3m, 33.33m));
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 2m));

        var now = await app.GetAsync(admin, invoice.Id);
        Assert.Equal((InvoiceStates.Cancelled, DocumentPhase.Cancelled), (now.State, now.Phase));
        Assert.Equal(0m, (await app.BalanceAsync(admin, invoice.Id)).Open);
        var events = (await app.EventsAsync(company)).Select(e => e.Type).ToList();
        Assert.Equal([InvoicingEvents.InvoiceIssued, InvoicingEvents.CreditNoteIssued, InvoicingEvents.CreditNoteIssued, InvoicingEvents.InvoiceCancelled], events);
    }

    [DatabaseFact]
    public async Task A_cancellation_waits_for_the_draft_of_a_credit_note()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceAsync(admin);
        var draft = await app.CreditAsync(admin, invoice, 1m);
        Assert.Equal("counter_drafts", await CodeAsync(() => app.CancelAsync(admin, invoice.Id)));
        Assert.Equal(InvoiceStates.Issued, (await app.GetAsync(admin, invoice.Id)).State);

        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(draft.Id, draft.Revision);
            return true;
        });
        Assert.Equal(InvoiceStates.Cancelled, (await app.CancelAsync(admin, invoice.Id)).State);
        Assert.Equal("GS-2026-0001", Assert.Single(await app.CreditNotesAsync(admin, invoice.Id)).Number);
    }

    [DatabaseFact]
    public async Task A_cancellation_that_fails_on_the_way_leaves_nothing_behind()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var invoice = await app.InvoiceAsync(admin);
        app.Probe.FailingIssue[company] = InvoicingDocuments.CreditNote;
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.CancelAsync(admin, invoice.Id));
        app.Probe.FailingIssue.Clear();

        var now = await app.GetAsync(admin, invoice.Id);
        Assert.Equal((InvoiceStates.Issued, invoice.Revision), (now.State, now.Revision));
        Assert.Empty(await app.CreditNotesAsync(admin, invoice.Id));
        Assert.Equal((238m, 0m), ((await app.BalanceAsync(admin, invoice.Id)).Open, (await app.BalanceAsync(admin, invoice.Id)).Credited));
        Assert.Equal([InvoicingEvents.InvoiceIssued], (await app.EventsAsync(company)).Select(e => e.Type));

        // the number was not used either
        await app.CancelAsync(admin, invoice.Id);
        Assert.Equal("GS-2026-0001", Assert.Single(await app.CreditNotesAsync(admin, invoice.Id)).Number);
    }

    [DatabaseFact]
    public async Task A_credit_note_always_has_its_invoice()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var input = await app.InputAsync(admin, InvoicingDocuments.CreditNote, await app.CustomerAsync(admin), Line("Gutschrift", 1m, -10m));
        Assert.Equal("credit_note_alone", await CodeAsync(() => app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.CreditNote, input))));
        Assert.Equal("credit_note_alone", await CodeAsync(() => app.DocsAsync(admin, d => d.CalculateAsync(InvoicingDocuments.CreditNote, input))));
        Assert.Equal(0, (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(InvoicingDocuments.CreditNote)))).Total);
    }

    [DatabaseFact]
    public async Task An_invoice_below_zero_is_refused_and_one_of_zero_is_paid_at_once()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var negative = await app.DraftAsync(admin, Line("Lautsprecher", 1m, 100m), Line("Abzug", -1m, 150m));
        var problem = Assert.Single(negative.Problems, p => p.Code == "invoice_negative");
        Assert.True(problem.Blocking);
        Assert.Contains("Gutschrift", problem.Text, StringComparison.Ordinal);
        Assert.NotNull(await CodeAsync(() => app.IssueAsync(admin, negative)));

        // given for free: issued, and nothing is owed
        var zero = await app.InvoiceAsync(admin, Line("Ersatzteil", 1m, 50m, 100m));
        Assert.Equal((0m, InvoiceStates.Paid, "RE-2026-0001"), (zero.Totals.Payable, zero.State, zero.Number));
        Assert.Equal([InvoicingEvents.InvoiceIssued, InvoicingEvents.InvoicePaid], (await app.EventsAsync(company)).Select(e => e.Type));
    }

    [DatabaseFact]
    public async Task The_draft_takes_the_e_invoice_format_from_the_contact()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        async Task<EInvoiceFormat> FormatAsync(Func<ContactInput, ContactInput> change)
        {
            var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin, change), Line("Montage", 1m, 85m));
            var draft = await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input));
            Assert.Equal(input.EInvoiceFormat ?? draft.EInvoiceFormat, draft.EInvoiceFormat);
            return draft.EInvoiceFormat;
        }

        Assert.Equal(EInvoiceFormat.Zugferd, await FormatAsync(c => c));
        Assert.Equal(EInvoiceFormat.XRechnung, await FormatAsync(c => c with { Name = "Stadt Hamburg", BuyerReference = "04011000-12345-03" }));
        Assert.Equal(EInvoiceFormat.None, await FormatAsync(c => c with { Kind = ContactKind.Person, Name = null, FirstName = "Jana", LastName = "Okafor" }));

        // the same from an order, which knows no e-invoice itself
        var order = await app.OrderAsync(admin, null, Line("Montage", 1m, 85m));
        Assert.Equal(EInvoiceFormat.Zugferd, (await app.PartAsync(admin, order)).EInvoiceFormat);
    }

    [DatabaseFact]
    public async Task An_issued_invoice_has_pdf_and_xml()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 2m, 100m));
        var invoice = await app.IssueAsync(admin, await app.PartAsync(admin, order));
        Task<T> OutputAsync<T>(Func<IDocumentOutput, Task<T>> action) => app.AsAsync(admin, sp => action(sp.GetRequiredService<IDocumentOutput>()));

        Assert.Equal("%PDF", Encoding.ASCII.GetString((await OutputAsync(o => o.PdfAsync(invoice.Id))).Content[..4]));
        var xml = Encoding.UTF8.GetString((await OutputAsync(o => o.XmlAsync(invoice.Id))).Content);
        Assert.Contains("RE-2026-0001", xml, StringComparison.Ordinal);
        Assert.Contains("238.00", xml, StringComparison.Ordinal);

        // the credit note has both too and names the invoice in the XML (BT-25)
        await app.CancelAsync(admin, invoice.Id);
        var credit = Assert.Single(await app.CreditNotesAsync(admin, invoice.Id));
        var back = Encoding.UTF8.GetString((await OutputAsync(o => o.XmlAsync(credit.Id))).Content);
        Assert.Contains("GS-2026-0001", back, StringComparison.Ordinal);
        Assert.Contains("RE-2026-0001", back, StringComparison.Ordinal);

        // the paper: what it is called, the order it comes from
        Assert.Contains("Stornorechnung", await app.PaperAsync(admin, credit.Id), StringComparison.Ordinal);
        Assert.Contains(order.Number!, await app.PaperAsync(admin, invoice.Id), StringComparison.Ordinal);
        var part = await app.IssueAsync(admin, await app.CreditAsync(admin, await app.InvoiceAsync(admin), 1m));
        Assert.Contains("Rechnungskorrektur", await app.PaperAsync(admin, part.Id), StringComparison.Ordinal);

        // the invoice asks for its money until its day, what takes it back asks for nothing
        var until = "biszum" + invoice.DueDate!.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        Assert.Contains(until, Flat(await app.PaperAsync(admin, invoice.Id)), StringComparison.Ordinal);
        Assert.DoesNotContain("Betragbiszum", Flat(await app.PaperAsync(admin, part.Id)), StringComparison.Ordinal);
        Assert.DoesNotContain("berweisenSie", Flat(await app.PaperAsync(admin, part.Id)), StringComparison.Ordinal);
    }

    /// <summary>The text of a paper without blanks and line ends, which depend on the width of the letters.</summary>
    private static string Flat(string paper) => string.Concat(paper.Where(c => !char.IsWhiteSpace(c)));

    [DatabaseFact]
    public async Task A_company_without_tax_number_gets_a_notice_and_may_issue()
    {
        var admin = TestActors.Admin(await app.CompanyAsync(complete: false));
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin, c => c with { Kind = ContactKind.Person, Name = null, LastName = "Okafor" }), Line("Montage", 1m, 85m));
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input));
        Assert.Contains(draft.Problems, p => p is { Code: "seller_tax_id_missing", Blocking: false });
        Assert.Equal(InvoiceStates.Issued, (await app.IssueAsync(admin, draft)).State);
    }

    [DatabaseFact]
    public async Task The_settings_of_the_module_start_a_new_invoice()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.SetAsync(company, ("invoicing.priceMode", "Gross"), ("invoicing.introduction", "Vielen Dank."), ("invoicing.terms", "Bitte Nummer angeben."));
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin));
        Assert.Equal((Domain.PriceMode.Gross, "Vielen Dank.", "Bitte Nummer angeben."), (input.PriceMode, input.IntroText, input.ClosingText));
    }

    [DatabaseFact]
    public async Task With_sales_off_invoices_are_written_as_before_and_no_order_is_offered()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin, null, Line("Lautsprecher", 10m, 40m));
        var part = await app.IssueAsync(admin, await app.PartAsync(admin, order, 6m));
        await app.WhileOffAsync(company, ModuleIds.Sales, async () =>
        {
            Assert.Equal("module_off", await CodeAsync(() => app.PartAsync(admin, order)));
            Assert.Equal(InvoiceStates.Issued, (await app.InvoiceAsync(admin)).State);

            // the invoice of the order lives on: read, credited, cancelled; its event still names the order
            Assert.Empty((await app.DocsAsync(admin, d => d.ChainAsync(part.Id))).Predecessors);
            await app.IssueAsync(admin, await app.CreditAsync(admin, part, 1m));
            await app.CancelAsync(admin, part.Id);
            Assert.Equal(order.Number, (await app.EventsAsync(company))[^1].Event.OrderNumber);
        });
        Assert.Equal(10m, Assert.Single(await app.DocsAsync(admin, d => d.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice))).Open);
    }
}
