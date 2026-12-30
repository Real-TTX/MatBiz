using System.Net;
using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Sales;

/// <summary>Quotes and orders against PostgreSQL: the way from one to the other, what blocks it, and what the outbox says about it.</summary>
[Collection(SalesCollection.Name)]
public sealed class SalesTests(SalesFactory app)
{
    private const string Quotes = SalesFactory.Api + "quotes";

    private const string Orders = SalesFactory.Api + "orders";

    [DatabaseFact]
    public async Task A_quote_gets_lines_and_totals_and_becomes_an_order()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var customer = await app.CustomerAsync(admin);
        var speaker = await app.ItemAsync(admin, "A-1", "Deckenlautsprecher", 89m, 52m);

        // as a client does it: prepare with the contact, a line from the item, one by hand, a text, two percent off
        var input = await client.PostJsonAsync<PrepareInput, DocumentInput>(Quotes + "/prepare", new PrepareInput(customer.Id));
        var line = await client.PostJsonAsync<LineRequest, DocumentLineInput>(Quotes + "/line", new LineRequest(input, speaker.Id, 8m));
        Assert.Equal(("A-1", 89m), (line.ItemNumber, line.UnitPrice));
        var quote = await client.PostJsonAsync<DocumentInput, DocumentDto>(Quotes, input with
        {
            Reference = "Bestellung 4711",
            Subject = "Beschallung",
            DiscountPercent = 2m,
            DiscountLabel = "Treue",
            CashDiscountPercent = 2m,
            CashDiscountDays = 7,
            Lines = [line, SalesFactory.TextLine("Montage nach Absprache."), SalesFactory.Line("Montage", 3.5m, 85m, 10m)],
        });

        // 712.00 + 267.75 = 979.75, less 19.60 (2 %) = 960.15 net, 182.43 tax
        Assert.Equal((979.75m, 19.60m, 960.15m, 182.43m, 1142.58m), (quote.Totals.LinesTotal, quote.Totals.Discount, quote.Totals.Net, quote.Totals.Tax, quote.Totals.Gross));
        Assert.Equal(("draft", 14, "Elbchaussee 209"), (quote.State, quote.PaymentTermDays, quote.ShippingAddress?.Street));
        quote = await client.PostJsonAsync<DocumentActionInput, DocumentDto>($"{Quotes}/{quote.Id}/actions/send", new DocumentActionInput(quote.Revision));
        Assert.Equal("sent", quote.State);

        var order = await client.PostJsonAsync<object, DocumentDto>($"{Quotes}/{quote.Id}/order", new { });
        Assert.Equal((SalesDocuments.Order, "open", DocumentPhase.Draft, "AU-2026-0001"), (order.TypeId, order.State, order.Phase, order.Number));
        Assert.Equal("accepted", (await client.GetJsonAsync<DocumentDto>($"{Quotes}/{quote.Id}")).State);

        // the same lines, addresses, terms and totals; the lines name those of the quote
        Assert.Equal(quote.Lines.Select(Content), order.Lines.Select(Content));
        Assert.Equal(quote.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => (Guid?)l.Id), order.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.SourceLineId));
        Assert.Equal((quote.ContactId, quote.Contact, quote.BillingAddress, quote.ShippingAddress), (order.ContactId, order.Contact, order.BillingAddress, order.ShippingAddress));
        Assert.Equal(
            (quote.PaymentTermDays, quote.CashDiscountPercent, quote.CashDiscountDays, quote.TaxCase, quote.PriceMode, quote.Currency),
            (order.PaymentTermDays, order.CashDiscountPercent, order.CashDiscountDays, order.TaxCase, order.PriceMode, order.Currency));
        Assert.Equal((quote.DiscountPercent, quote.DiscountAmount, quote.DiscountLabel), (order.DiscountPercent, order.DiscountAmount, order.DiscountLabel));
        Assert.Equal(("Bestellung 4711", "Beschallung"), (order.Reference, order.Subject));
        AssertSameTotals(quote, order);

        // the chain from both ends
        Assert.Equal(order.Id, Assert.Single((await client.GetJsonAsync<DocumentChainDto>($"{Quotes}/{quote.Id}/chain")).Successors).Id);
        Assert.Equal(quote.Id, Assert.Single((await client.GetJsonAsync<DocumentChainDto>($"{Orders}/{order.Id}/chain")).Predecessors).Id);

        // nothing is left for a second one, and the refused call left nothing behind
        using var second = await client.PostJsonAsync($"{Quotes}/{quote.Id}/order", new { });
        await second.ProblemAsync(HttpStatusCode.UnprocessableEntity, SalesService.NothingOpen);
        Assert.Equal(1, (await client.GetJsonAsync<DocumentPage>(Orders)).Total);
    }

    /// <summary>The numbers of the mockup: 5500.20, less 54.82 as an amount, 5445.38 net, 1034.62 tax, 6480.00 gross, in the quote and in the order.</summary>
    [DatabaseFact]
    public async Task A_discount_as_an_amount_is_the_same_in_the_quote_and_in_the_order()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var draft = await app.QuoteAsync(admin, SalesFactory.MockupLines());
        draft = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { DiscountAmount = 54.82m, DiscountLabel = "Nachlass auf runden Endbetrag" }, draft.Revision));
        var quote = await app.ActAsync(admin, draft, QuoteActions.Send);
        Assert.Equal((5500.20m, 54.82m, 5445.38m, 1034.62m, 6480.00m), (quote.Totals.LinesTotal, quote.Totals.Discount, quote.Totals.Net, quote.Totals.Tax, quote.Totals.Gross));

        var order = await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id));
        Assert.Equal((54.82m, "Nachlass auf runden Endbetrag"), (order.DiscountAmount, order.DiscountLabel));
        AssertSameTotals(quote, order);

        // and it stays so when the order is confirmed
        AssertSameTotals(quote, await app.ActAsync(admin, order, OrderActions.Confirm));
    }

    [DatabaseFact]
    public async Task Two_orders_from_one_quote_share_its_discount_to_the_cent()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var draft = await app.QuoteAsync(admin, SalesFactory.MockupLines());
        draft = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { DiscountAmount = 54.82m }, draft.Revision));
        var quote = await app.ActAsync(admin, draft, QuoteActions.Send);

        var first = await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id, [new SuccessorLineInput(quote.Lines[0].Id, 3m)]));
        var rest = await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id));
        Assert.True(first.DiscountAmount > 0m && rest.DiscountAmount > 0m);
        Assert.Equal((54.82m, 5500.20m, 5445.38m), (first.DiscountAmount + rest.DiscountAmount, first.Totals.LinesTotal + rest.Totals.LinesTotal, first.Totals.Net + rest.Totals.Net));
    }

    [DatabaseFact]
    public async Task A_quote_has_its_number_as_a_draft_and_is_fixed_when_sent()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var quote = await app.QuoteAsync(admin);
        Assert.Equal(("AN-2026-0001", DocumentPhase.Draft), (quote.Number, quote.Phase));

        // a draft can be changed and keeps its number
        quote = await app.DocsAsync(admin, d => d.UpdateAsync(quote.Id, DocumentInputs.From(quote) with { Subject = "Neu" }, quote.Revision));
        var sent = await app.ActAsync(admin, quote, QuoteActions.Send);
        Assert.Equal(("AN-2026-0001", DocumentPhase.Issued, "sent"), (sent.Number, sent.Phase, sent.State));
        Assert.True((await app.DocsAsync(admin, d => d.VerifyAsync(sent.Id))) is { IsFixed: true, IsValid: true });

        using var changed = await client.PutAsync(new Uri($"{Quotes}/{sent.Id}", UriKind.Relative), Json(DocumentInputs.From(sent) with { Subject = "Zu sp\u00e4t", Revision = sent.Revision }));
        await changed.ProblemAsync(HttpStatusCode.UnprocessableEntity, DocumentGuard.IssuedCode);
        Assert.Equal("Neu", (await app.DocsAsync(admin, d => d.GetAsync(sent.Id)))!.Subject);
        Assert.Equal(DocumentGuard.IssuedCode, await RefusedAsync(() => app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(sent.Id, sent.Revision);
            return true;
        })));
        Assert.Equal("AN-2026-0002", (await app.QuoteAsync(admin)).Number);
    }

    [DatabaseFact]
    public async Task A_new_quote_is_valid_for_the_days_of_the_setting()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        using var client = app.ClientAs(admin);
        var today = new DateOnly(2026, 6, 15);
        var before = await client.PostJsonAsync<PrepareInput, DocumentInput>(Quotes + "/prepare", new PrepareInput());
        Assert.Equal((today, today.AddDays(30), PriceMode.Net), (before.DocumentDate, before.ValidUntil, before.PriceMode));

        await app.SetAsync(
            company,
            (SalesModule.QuoteValidDays, "14"), (SalesModule.PriceModeKey, "Gross"), (SalesModule.QuoteIntro, "Danke f\u00fcr die Anfrage."), (SalesModule.QuoteClosing, "Bis bald."),
            (SalesModule.OrderIntro, "Danke f\u00fcr den Auftrag."), (SalesModule.OrderClosing, "Wir legen los."));
        var quote = await client.PostJsonAsync<PrepareInput, DocumentInput>(Quotes + "/prepare", new PrepareInput());
        Assert.Equal((today.AddDays(14), PriceMode.Gross, "Danke f\u00fcr die Anfrage.", "Bis bald."), (quote.ValidUntil, quote.PriceMode, quote.IntroText, quote.ClosingText));

        // an order never ends; it has its own texts
        var order = await client.PostJsonAsync<PrepareInput, DocumentInput>(Orders + "/prepare", new PrepareInput());
        Assert.Equal((null, PriceMode.Gross, "Danke f\u00fcr den Auftrag.", "Wir legen los."), (order.ValidUntil, order.PriceMode, order.IntroText, order.ClosingText));
    }

    [DatabaseFact]
    public async Task Valid_until_is_not_before_the_date()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var quote = await app.QuoteAsync(admin);
        Task<DocumentDto> UntilAsync(DocumentDto d, DateOnly? until) => app.DocsAsync(admin, docs => docs.UpdateAsync(d.Id, DocumentInputs.From(d) with { ValidUntil = until }, d.Revision));

        // a draft is kept with the problem at its field, but it is not sent
        quote = await UntilAsync(quote, quote.DocumentDate.AddDays(-1));
        var problem = Assert.Single(quote.Problems, p => p.Code == SalesValidator.ValidUntilBeforeDate);
        Assert.Equal((nameof(DocumentInput.ValidUntil), true), (problem.Field, problem.Blocking));
        var refused = await Assert.ThrowsAsync<DocumentProblemsException>(() => app.ActAsync(admin, quote, QuoteActions.Send));
        Assert.Equal(SalesValidator.ValidUntilBeforeDate, Assert.Single(refused.Problems).Code);

        // the same day is fine, and so is none
        quote = await UntilAsync(quote, quote.DocumentDate);
        Assert.Empty(quote.Problems);
        quote = await UntilAsync(quote, null);
        Assert.Empty(quote.Problems);
        Assert.Equal("sent", (await app.ActAsync(admin, quote, QuoteActions.Send)).State);
    }

    [DatabaseFact]
    public async Task A_reference_has_at_most_a_hundred_characters()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        foreach (var document in new[] { await app.QuoteAsync(admin), await app.OrderAsync(admin) })
        {
            var action = document.TypeId == SalesDocuments.Quote ? QuoteActions.Send : OrderActions.Confirm;
            var longer = await app.DocsAsync(admin, d => d.UpdateAsync(document.Id, DocumentInputs.From(document) with { Reference = new string('x', 101) }, document.Revision));
            Assert.Equal([SalesValidator.ReferenceTooLong], longer.Problems.Select(p => p.Code));
            await Assert.ThrowsAsync<DocumentProblemsException>(() => app.ActAsync(admin, longer, action));
            var fits = await app.DocsAsync(admin, d => d.UpdateAsync(document.Id, DocumentInputs.From(longer) with { Reference = new string('x', 100) }, longer.Revision));
            Assert.Equal(DocumentPhase.Issued, (await app.ActAsync(admin, fits, action)).Phase);
        }
    }

    [DatabaseFact]
    public async Task Confirming_needs_a_line_and_cancelling_needs_a_reason()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var customer = await app.CustomerAsync(admin);
        var empty = await app.DocsAsync(admin, async d => await d.CreateAsync(SalesDocuments.Order, await app.InputAsync(admin, SalesDocuments.Order, customer.Id)));
        await Assert.ThrowsAsync<DocumentProblemsException>(() => app.ActAsync(admin, empty, OrderActions.Confirm));
        Assert.Equal("open", (await app.DocsAsync(admin, d => d.GetAsync(empty.Id)))!.State);

        // open and confirmed orders are cancelled with a reason only
        var confirmed = await app.ActAsync(admin, await app.OrderAsync(admin), OrderActions.Confirm);
        foreach (var order in new[] { empty, confirmed })
        {
            var refused = await Assert.ThrowsAsync<BizException>(() => app.ActAsync(admin, order, OrderActions.Cancel, "  "));
            Assert.Equal(("required", "reason"), (refused.Code, refused.Field));
            var cancelled = await app.ActAsync(admin, order, OrderActions.Cancel, "Kunde hat abgesagt");
            Assert.Equal(("cancelled", DocumentPhase.Cancelled, "Kunde hat abgesagt"), (cancelled.State, cancelled.Phase, cancelled.StateReason));
            Assert.Empty(cancelled.Actions);
            Assert.Equal("action_not_allowed", await RefusedAsync(() => app.ActAsync(admin, cancelled, OrderActions.Confirm)));
        }

        // a rejection may say why, it need not
        var rejected = await app.ActAsync(admin, await app.SentQuoteAsync(admin), QuoteActions.Reject);
        Assert.Equal(("rejected", null), (rejected.State, rejected.StateReason));
        Assert.Equal("Zu teuer", (await app.ActAsync(admin, await app.SentQuoteAsync(admin), QuoteActions.Reject, "Zu teuer")).StateReason);
    }

    [DatabaseFact]
    public async Task An_order_given_up_as_a_draft_was_never_fixed_and_prints_as_a_draft()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var cancelled = await app.ActAsync(admin, await app.OrderAsync(admin), OrderActions.Cancel, "Doppelt erfasst");
        Assert.Equal((null, null), (cancelled.IssuedAt, cancelled.ContentHash));
        Assert.True((await app.DocsAsync(admin, d => d.VerifyAsync(cancelled.Id))) is { IsFixed: false, IsValid: true });
        using var pdf = await client.GetAsync(new Uri($"{Orders}/{cancelled.Id}/pdf", UriKind.Relative));
        Assert.Equal((HttpStatusCode.OK, "application/pdf"), (pdf.StatusCode, pdf.Content.Headers.ContentType?.MediaType));

        // it is over: nobody changes or deletes it
        Assert.Equal(DocumentGuard.IssuedCode, await RefusedAsync(() => app.DocsAsync(admin, d => d.UpdateAsync(cancelled.Id, DocumentInputs.From(cancelled) with { Subject = "Doch" }, cancelled.Revision))));
    }

    [DatabaseFact]
    public async Task Only_an_order_that_was_confirmed_keeps_its_contact()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        foreach (var confirmed in new[] { false, true })
        {
            var order = await app.OrderAsync(admin);
            order = confirmed ? await app.ActAsync(admin, order, OrderActions.Confirm) : order;
            await app.ActAsync(admin, order, OrderActions.Cancel, "Doppelt erfasst");
            var contact = order.ContactId!.Value;
            Assert.Equal(confirmed ? order.DocumentDate : (DateOnly?)null, await app.AsAsync(admin, sp => sp.GetServices<IContactUsage>().OfType<DocumentContactUsage>().Single().LastUsedAsync(contact)));
            Assert.Equal(confirmed ? ContactRemoval.Locked : ContactRemoval.Deleted, await app.AsAsync(admin, sp => sp.GetRequiredService<ContactService>().DeleteAsync(contact)));
        }
    }

    [DatabaseFact]
    public async Task An_order_from_a_quote_that_is_only_sent_cannot_be_confirmed()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var quote = await app.SentQuoteAsync(admin);

        // POST orders/from is the way of the core: it accepts nothing
        var order = await client.PostJsonAsync<SuccessorInput, DocumentDto>(Orders + "/from", new SuccessorInput(SalesDocuments.Order, [quote.Id]));
        Assert.Equal("sent", (await app.DocsAsync(admin, d => d.GetAsync(quote.Id)))!.State);
        Assert.Contains(order.Problems, p => p.Code == SalesValidator.QuoteNotAccepted && p.Blocking);
        using (var refused = await client.PostJsonAsync($"{Orders}/{order.Id}/actions/confirm", new DocumentActionInput(order.Revision)))
        {
            await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity, "document_problems");
        }

        // also after somebody changed the order, and after its lines were written anew (the link stays)
        var anew = await app.DocsAsync(admin, d => d.UpdateAsync(order.Id, DocumentInputs.From(order) with { Lines = [SalesFactory.Line("Anders", 1m, 10m)] }, order.Revision));
        var blocked = await Assert.ThrowsAsync<DocumentProblemsException>(() => app.ActAsync(admin, anew, OrderActions.Confirm));
        Assert.Equal([SalesValidator.QuoteNotAccepted], blocked.Problems.Select(p => p.Code));

        // once the quote is accepted, the order is confirmed; a rejected one never lets it
        await app.ActAsync(admin, quote, QuoteActions.Accept);
        Assert.Equal("confirmed", (await app.ActAsync(admin, anew, OrderActions.Confirm)).State);

        var other = await app.SentQuoteAsync(admin);
        var from = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(SalesDocuments.Order, [other.Id])));
        await app.ActAsync(admin, other, QuoteActions.Reject);
        await Assert.ThrowsAsync<DocumentProblemsException>(() => app.ActAsync(admin, from, OrderActions.Confirm));
    }

    [DatabaseFact]
    public async Task Only_a_sent_or_accepted_quote_becomes_an_order()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var draft = await app.QuoteAsync(admin);
        Assert.Equal(SalesService.QuoteNotSent, await RefusedAsync(() => app.SalesAsync(admin, s => s.ToOrderAsync(draft.Id))));
        var rejected = await app.ActAsync(admin, await app.SentQuoteAsync(admin), QuoteActions.Reject);
        Assert.Equal(SalesService.QuoteNotSent, await RefusedAsync(() => app.SalesAsync(admin, s => s.ToOrderAsync(rejected.Id))));

        // an order is no quote, and an unknown id is none either
        var order = await app.OrderAsync(admin);
        Assert.Equal("not_found", await RefusedAsync(() => app.SalesAsync(admin, s => s.ToOrderAsync(order.Id))));
        Assert.Equal("not_found", await RefusedAsync(() => app.SalesAsync(admin, s => s.ToOrderAsync(Guid.NewGuid()))));

        // an accepted one does, also after its last day
        var accepted = await app.ActAsync(admin, await app.SentQuoteAsync(admin), QuoteActions.Accept);
        Assert.Equal("open", (await app.SalesAsync(admin, s => s.ToOrderAsync(accepted.Id))).State);
        Assert.Equal(2, (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(SalesDocuments.Order)))).Total);
    }

    [DatabaseFact]
    public async Task A_quote_becomes_an_order_in_parts_and_never_more_than_is_open()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var quote = await app.SentQuoteAsync(admin, SalesFactory.Line("Lautsprecher", 10m, 50m), SalesFactory.Line("Kabel", 3m, 20m));
        var (speakers, cable) = (quote.Lines[0].Id, quote.Lines[1].Id);

        // what is refused leaves the quote unanswered
        foreach (var (lines, code) in new (SuccessorLineInput[], string)[]
        {
            ([new(speakers, 11m)], "quantity_exceeds_open"), ([new(Guid.NewGuid(), 1m)], "invalid"), ([new(speakers, 0m)], "invalid"), ([new(speakers, 1m), new(speakers, 1m)], "invalid"),
            ([new(speakers, -1m)], "invalid"), ([new(speakers, 0.0004m)], "invalid"),
        })
        {
            Assert.Equal(code, await RefusedAsync(() => app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id, lines))));
        }

        // so does an id that is taken: the quote's own, or that of an order deleted before
        var deleted = await app.OrderAsync(admin);
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(deleted.Id, deleted.Revision);
            return true;
        });
        foreach (var taken in new[] { quote.Id, deleted.Id })
        {
            Assert.Equal("invalid", await RefusedAsync(() => app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id, null, taken))));
        }

        var untouched = (await app.DocsAsync(admin, d => d.GetAsync(quote.Id)))!;
        Assert.Equal(("sent", quote.Revision), (untouched.State, untouched.Revision));
        Assert.Equal([SalesEvents.QuoteSent], (await app.EventsAsync(company)).Select(e => e.Type));
        Assert.Equal(0, (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(SalesDocuments.Order)))).Total);

        var first = await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id, [new SuccessorLineInput(speakers, 4m)]));
        Assert.Equal([("Lautsprecher", 4m)], first.Lines.Select(l => (l.Name, l.Quantity)));
        Assert.Equal("quantity_exceeds_open", await RefusedAsync(() => app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id, [new SuccessorLineInput(speakers, 7m)]))));
        var rest = await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id));
        Assert.Equal([("Lautsprecher", 6m), ("Kabel", 3m)], rest.Lines.Select(l => (l.Name, l.Quantity)));
        Assert.Equal(SalesService.NothingOpen, await RefusedAsync(() => app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id))));
        Assert.Equal(cable, rest.Lines[1].SourceLineId);

        // both together are the quote
        Assert.Equal((quote.Totals.Net, quote.Totals.Gross), (first.Totals.Net + rest.Totals.Net, first.Totals.Gross + rest.Totals.Gross));

        // a cancelled order gives its part back
        await app.ActAsync(admin, first, OrderActions.Cancel, "Umentschieden");
        Assert.Equal([("Lautsprecher", 4m)], (await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id))).Lines.Select(l => (l.Name, l.Quantity)));
    }

    [DatabaseFact]
    public async Task A_deduction_goes_into_the_order_with_its_sign_or_without()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        foreach (var asked in new[] { -1m, 1m })
        {
            var quote = await app.SentQuoteAsync(admin, SalesFactory.Line("Lautsprecher", 2m, 100m), SalesFactory.Line("Gutschein", -1m, 30m));
            var order = await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id, [new SuccessorLineInput(quote.Lines[0].Id, 2m), new SuccessorLineInput(quote.Lines[1].Id, asked)]));
            AssertSameTotals(quote, order);
        }
    }

    [DatabaseFact]
    public async Task Two_clicks_at_the_same_moment_make_one_order()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        foreach (var accepted in new[] { false, true })
        {
            var quote = await app.SentQuoteAsync(admin);
            quote = accepted ? await app.ActAsync(admin, quote, QuoteActions.Accept) : quote;
            var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
            {
                try
                {
                    return (await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id))).Id.ToString();
                }
                catch (BizException ex)
                {
                    return ex.Code;
                }
            }));

            Assert.Equal(5, results.Count(r => r == SalesService.NothingOpen));
            var made = Guid.Parse(Assert.Single(results, r => r != SalesService.NothingOpen));
            var chain = await app.DocsAsync(admin, d => d.ChainAsync(quote.Id));
            Assert.Equal(made, Assert.Single(chain.Successors).Id);
        }

        // each quote was accepted once, whoever came first
        Assert.Equal(2, (await app.EventsAsync(company)).Count(e => e.Type == SalesEvents.QuoteAccepted));

        // the numbers of the refused ones were never used
        Assert.Equal("AU-2026-0003", (await app.OrderAsync(admin)).Number);
    }

    [DatabaseFact]
    public async Task The_same_id_sent_twice_answers_the_same_order()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var quote = await app.SentQuoteAsync(admin);
        var id = Guid.CreateVersion7();
        using var first = await client.PostJsonAsync($"{Quotes}/{quote.Id}/order", new QuoteToOrderInput(null, id));
        using var again = await client.PostJsonAsync($"{Quotes}/{quote.Id}/order", new QuoteToOrderInput(null, id));
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (first.StatusCode, again.StatusCode));
        Assert.EndsWith("sales/orders/" + id, first.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal(id, (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(SalesDocuments.Order)))).Items.Single().Id);
    }

    [DatabaseFact]
    public async Task An_order_with_an_issued_successor_is_not_cancelled()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.ActAsync(admin, await app.OrderAsync(admin), OrderActions.Confirm);
        var delivery = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(FollowModule.Delivery, [order.Id])));
        var issued = await app.ActAsync(admin, delivery, "issue");
        Assert.Equal(SalesHandler.HasSuccessors, await RefusedAsync(() => app.ActAsync(admin, order, OrderActions.Cancel, "Storno")));
        Assert.Equal("confirmed", (await app.DocsAsync(admin, d => d.GetAsync(order.Id)))!.State);

        // completing is possible all the time: the delivery is what completes an order
        var other = await app.ActAsync(admin, await app.OrderAsync(admin), OrderActions.Confirm);
        await app.ActAsync(admin, await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(FollowModule.Delivery, [other.Id]))), "issue");
        Assert.Equal("completed", (await app.ActAsync(admin, other, OrderActions.Complete)).State);

        // once the delivery is taken back the order can be cancelled
        await app.ActAsync(admin, issued, "withdraw");
        Assert.Equal("cancelled", (await app.ActAsync(admin, order, OrderActions.Cancel, "Storno")).State);
    }

    [DatabaseFact]
    public async Task Somebody_who_may_not_read_the_successor_cannot_cancel_the_order_either()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.ActAsync(admin, await app.OrderAsync(admin), OrderActions.Confirm);
        var delivery = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(FollowModule.Delivery, [order.Id])));
        delivery = await app.ActAsync(admin, delivery, "issue");

        // the chain does not show it to them, and still the order stays: the answer says why, not what was made from it
        var clerk = TestActors.Person(company, SalesModule.OrdersRead, SalesModule.OrdersWrite);
        Assert.Empty((await app.DocsAsync(clerk, d => d.ChainAsync(order.Id))).Successors);
        using (var client = app.ClientAs(clerk))
        using (var refused = await client.PostJsonAsync($"{Orders}/{order.Id}/actions/cancel", new DocumentActionInput(order.Revision, "Storno")))
        {
            var answer = await refused.Content.ReadAsStringAsync();
            await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity, SalesHandler.HasSuccessors);
            Assert.DoesNotContain(delivery.Number!, answer, StringComparison.Ordinal);
            Assert.DoesNotContain(delivery.Id.ToString(), answer, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal(("confirmed", order.Revision), ((await app.DocsAsync(admin, d => d.GetAsync(order.Id)))!.State, (await app.DocsAsync(admin, d => d.GetAsync(order.Id)))!.Revision));

        // taken back, the same person may
        await app.ActAsync(admin, delivery, "withdraw");
        Assert.Equal("cancelled", (await app.ActAsync(clerk, order, OrderActions.Cancel, "Storno")).State);
    }

    [DatabaseFact]
    public async Task A_draft_made_from_an_order_does_not_hold_it_but_is_never_issued_after_it_was_cancelled()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var order = await app.ActAsync(admin, await app.OrderAsync(admin), OrderActions.Confirm);
        var draft = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(FollowModule.Delivery, [order.Id])));
        Assert.Equal("cancelled", (await app.ActAsync(admin, order, OrderActions.Cancel, "Storno")).State);
        Assert.Equal("document_problems", await RefusedAsync(() => app.ActAsync(admin, draft, "issue")));
        Assert.Contains((await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Problems, p => p.Code == "source_cancelled");
        Assert.Equal(DocumentPhase.Draft, (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Phase);
    }

    [DatabaseFact]
    public async Task Cancelling_waits_for_the_successor_that_is_being_issued()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.ActAsync(admin, await app.OrderAsync(admin), OrderActions.Confirm);
        var delivery = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(FollowModule.Delivery, [order.Id])));
        app.Probe.IssueDelay[company] = TimeSpan.FromMilliseconds(700);
        var reached = app.Probe.Reached.GetOrAdd(company, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var issuing = app.ActAsync(admin, delivery, "issue");
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(20));

        // the delivery is in the middle of its issue: the order looks free, but its row is held
        Assert.Equal(SalesHandler.HasSuccessors, await RefusedAsync(() => app.ActAsync(admin, order, OrderActions.Cancel, "Storno")));
        Assert.Equal(DocumentPhase.Issued, (await issuing).Phase);
    }

    [DatabaseFact]
    public async Task Quotes_and_orders_have_no_counter_documents()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        using var client = app.ClientAs(admin);
        var quote = await app.SentQuoteAsync(admin);
        var order = await app.ActAsync(admin, await app.OrderAsync(admin), OrderActions.Confirm);
        foreach (var (address, document) in new[] { (Quotes, quote), (Orders, order) })
        {
            using var refused = await client.PostJsonAsync($"{address}/{document.Id}/counter", new CounterInput());
            await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity, SalesValidator.CounterNotSupported);
            Assert.Equal(1, (await client.GetJsonAsync<DocumentPage>(address)).Total);
        }
    }

    [DatabaseFact]
    public async Task Every_transition_publishes_its_event_once_with_the_lines()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var speaker = await app.ItemAsync(admin, "A-1", "Deckenlautsprecher", 89m, 52m);

        // a transition that is refused or fails leaves none
        var quote = await app.QuoteAsync(admin, SalesFactory.Line(speaker, 8m), SalesFactory.TextLine("Nur Text"), SalesFactory.Line("Montage", 2m, 85m, 10m));
        app.Probe.FailingIssue[company] = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.ActAsync(admin, quote, QuoteActions.Send));
        app.Probe.FailingIssue.TryRemove(company, out _);
        await Assert.ThrowsAsync<BizConflictException>(() => app.DocsAsync(admin, d => d.TransitionAsync(quote.Id, QuoteActions.Send, quote.Revision + 5)));
        Assert.Empty(await app.EventsAsync(company));

        quote = await app.ActAsync(admin, quote, QuoteActions.Send);
        var order = await app.SalesAsync(admin, s => s.ToOrderAsync(quote.Id));
        order = await app.DocsAsync(admin, d => d.UpdateAsync(order.Id, DocumentInputs.From(order) with { Reference = "B-7", Fields = Delivery("2026-07-01") }, order.Revision));
        await Assert.ThrowsAsync<BizException>(() => app.ActAsync(admin, order, OrderActions.Cancel));

        // a reason belongs to an action that asks for one or offers it: a confirmation has none, whatever the form sent along
        order = await app.ActAsync(admin, order, OrderActions.Confirm, "Kunde springt ab");
        Assert.Null(order.StateReason);
        await app.ActAsync(admin, order, OrderActions.Complete);
        await app.ActAsync(admin, await app.SentQuoteAsync(admin), QuoteActions.Reject, "Zu teuer");
        await app.ActAsync(admin, await app.OrderAsync(admin), OrderActions.Cancel, "Doppelt");

        var events = await app.EventsAsync(company);
        Assert.Equal(
            [SalesEvents.QuoteSent, SalesEvents.QuoteAccepted, SalesEvents.OrderConfirmed, SalesEvents.OrderCompleted, SalesEvents.QuoteSent, SalesEvents.QuoteRejected, SalesEvents.OrderCancelled],
            events.Select(e => e.Type));

        var confirmed = JsonSerializer.Deserialize<SalesDocumentEvent>(events[2].Payload, PageKit.Json)!;
        Assert.Equal((order.Id, SalesDocuments.Order, order.Number, "confirmed"), (confirmed.AppId, confirmed.TypeId, confirmed.Number, confirmed.State));
        Assert.Equal((quote.Id, new DateOnly(2026, 7, 1), "B-7", null), (confirmed.SourceAppId, confirmed.DeliveryDate, confirmed.Reference, confirmed.Reason));
        Assert.Equal((order.ContactId, order.Contact!.Name, order.Contact.Number), (confirmed.ContactAppId, confirmed.ContactName, confirmed.ContactNumber));
        Assert.Equal((865.00m, 164.35m, 1029.35m), (confirmed.Net, confirmed.Tax, confirmed.Gross));
        Assert.Equal(
            [(order.Lines[0].Id, 1, (Guid?)speaker.Id, "A-1", 8m, 89m, 712m), (order.Lines[2].Id, 3, null, null, 2m, 85m, 153m)],
            confirmed.Lines.Select(l => (l.LineAppId, l.Position, l.ItemAppId, l.ItemNumber, l.Quantity, l.UnitPrice, l.Amount)));
        Assert.All(confirmed.Lines, l => Assert.Equal(19m, l.TaxPercent));

        // what only some people may see never leaves in an event
        Assert.DoesNotContain(events, e => e.Payload.Contains("52", StringComparison.Ordinal) && e.Payload.Contains("urchase", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Nur Text", events[2].Payload, StringComparison.Ordinal);
        Assert.Equal("Zu teuer", JsonSerializer.Deserialize<SalesDocumentEvent>(events[5].Payload, PageKit.Json)!.Reason);
        Assert.Null(JsonSerializer.Deserialize<SalesDocumentEvent>(events[0].Payload, PageKit.Json)!.SourceAppId);
    }

    [DatabaseFact]
    public async Task A_type_stores_only_the_dates_it_has()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var customer = await app.CustomerAsync(admin);
        var day = new DateOnly(2026, 6, 20);
        var input = await app.InputAsync(admin, SalesDocuments.Order, customer.Id, SalesFactory.Line("Lautsprecher", 1m, 100m))
            with { SupplyDate = day, SupplyDateTo = day.AddDays(2), ValidUntil = day, DueDate = day, CashDiscountPercent = 2m, CashDiscountDays = 7, Fields = Delivery("2026-07-01") };
        var order = await app.DocsAsync(admin, d => d.CreateAsync(SalesDocuments.Order, input));
        Assert.Equal((null, null, null, null), (order.SupplyDate, order.SupplyDateTo, order.ValidUntil, order.DueDate));

        // the terms are agreed, but there is no day to pay until
        Assert.Equal((14, 2m, 7, null), (order.PaymentTermDays, order.CashDiscountPercent, order.CashDiscountDays, order.Totals.CashDiscount));
        Assert.Equal("2026-07-01", order.Fields[SalesDocuments.DeliveryDate].GetString());

        var quote = await app.DocsAsync(admin, d => d.CreateAsync(SalesDocuments.Quote, input with { Fields = null }));
        Assert.Equal((null, day, null), (quote.SupplyDate, quote.ValidUntil, quote.DueDate));
    }

    [DatabaseFact]
    public async Task A_successor_takes_the_fields_it_is_made_with()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var quote = await app.SentQuoteAsync(admin, SalesFactory.Line("Lautsprecher", 1m, 100m));
        var id = Guid.NewGuid();

        // a value of the wrong type is refused before anything is stored: the id stays free
        var wrong = await Assert.ThrowsAsync<BizException>(() => MakeAsync(Delivery("bald")));
        Assert.Equal(("field_invalid", "Fields." + SalesDocuments.DeliveryDate), (wrong.Code, wrong.Field));
        var order = await MakeAsync(new(Delivery("2026-07-01")) { ["unknown"] = JsonSerializer.SerializeToElement("x") });
        var (key, value) = Assert.Single(order.Fields);
        Assert.Equal((id, 1L, SalesDocuments.DeliveryDate, "2026-07-01"), (order.Id, order.Revision, key, value.GetString()));

        // an order has no day of supply, whoever sends one
        Assert.Null(order.SupplyDate);

        Task<DocumentDto> MakeAsync(Dictionary<string, JsonElement> fields) =>
            app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(SalesDocuments.Order, [quote.Id], Id: id, SupplyDate: new DateOnly(2026, 6, 20), Fields: fields)));
    }

    private static Dictionary<string, JsonElement> Delivery(string day) => new() { [SalesDocuments.DeliveryDate] = JsonSerializer.SerializeToElement(day) };

    private static System.Net.Http.Json.JsonContent Json<T>(T body) => System.Net.Http.Json.JsonContent.Create(body, options: PageKit.Json);

    private static (DocumentLineKind, Guid?, string?, string, decimal, string?, decimal, decimal, string?, decimal, decimal) Content(DocumentLineDto l) =>
        (l.Kind, l.ItemId, l.ItemNumber, l.Name, l.Quantity, l.Unit, l.UnitPrice, l.DiscountPercent, l.TaxCase, l.TaxPercent, l.Amount);

    private static void AssertSameTotals(DocumentDto quote, DocumentDto order)
    {
        Assert.Equal(
            (quote.Totals.LinesTotal, quote.Totals.Discount, quote.Totals.Net, quote.Totals.Tax, quote.Totals.Gross, quote.Totals.Payable),
            (order.Totals.LinesTotal, order.Totals.Discount, order.Totals.Net, order.Totals.Tax, order.Totals.Gross, order.Totals.Payable));
        Assert.Equal(quote.Totals.TaxLines, order.Totals.TaxLines);
    }

    private static async Task<string> RefusedAsync<T>(Func<Task<T>> action) => (await Assert.ThrowsAnyAsync<BizException>(action)).Code;
}
