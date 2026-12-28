using System.Net;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Items.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Tax.TaxFactory;

namespace MatBiz.Tests.Tax;

/// <summary>
/// The tax case proposed for a document written by hand follows what it sells: a business in another country buys services under another case than goods,
/// and a document with both has the right one at each line. What a person chose stays.
/// </summary>
[Collection(TaxCollection.Name)]
public sealed class SupplyProposalTests(TaxFactory app)
{
    private const string Unclear = "tax_supply_unclear";

    private const string Invoices = "/api/apps/v1/invoicing/invoices";

    [DatabaseFact]
    public async Task An_invoice_of_services_to_a_business_in_the_union_is_no_supply_of_goods()
    {
        var admin = await StartAsync();
        var paris = await app.FrenchAsync(admin);
        var service = await ItemAsync(admin, ItemKind.Service);
        var draft = await WriteAsync(admin, InvoicingDocuments.Invoice, paris, d => d with { SupplyDate = InMay(4), DocumentDate = InMay(4) }, service, service);
        Assert.Equal((TaxCaseKeys.EuService, 0m), (draft.TaxCase, draft.Totals.Tax));
        Assert.All(draft.Lines, l => Assert.Equal((TaxCaseKeys.EuService, null), (l.TaxCase, l.OwnTaxCase)));
        Assert.DoesNotContain(draft.Problems, p => p.Code == Unclear);
        Assert.Contains("Steuerschuldnerschaft", Assert.Single(draft.Notes).Text, StringComparison.Ordinal);

        // the page of the head marks the same case as the proposal
        var page = WebUtility.HtmlDecode(await app.ClientAs(admin).AssertPageAsync("/invoicing/Invoices/Edit?id=" + draft.Id));
        Assert.Equal(TaxCaseKeys.EuService, EditorForms.FormOf(page)["Input.TaxCase"]);
        Assert.Equal(TaxCaseKeys.EuService, await EditorAsync(admin, e => e.SuggestTaxCaseAsync(InvoicingDocuments.Invoice, DocumentInputs.From(draft))));

        // the recapitulative statement and the return name a service
        var issued = await app.IssueAsync(admin, draft);
        await AssertStatementAsync(admin, (RecapitulativeKind.Service, 200m));

        // so does what takes it back
        var credit = await app.CreditAsync(admin, issued, 1m);
        Assert.Equal((TaxCaseKeys.EuService, TaxCaseKeys.EuService), (credit.TaxCase, credit.Lines[0].TaxCase));
    }

    [DatabaseFact]
    public async Task Goods_and_services_on_one_invoice_have_their_own_cases()
    {
        var admin = await StartAsync();
        var paris = await app.FrenchAsync(admin);
        var (goods, service) = (await ItemAsync(admin, ItemKind.Goods), await ItemAsync(admin, ItemKind.Service));

        // whichever comes first
        foreach (var items in new[] { new[] { goods, service }, [service, goods] })
        {
            var draft = await WriteAsync(admin, InvoicingDocuments.Invoice, paris, d => d with { SupplyDate = InMay(4), DocumentDate = InMay(4) }, items);
            Assert.Equal(TaxCaseKeys.IntraEuSupply, draft.TaxCase);
            Assert.Equal(items.Select(i => i == service ? TaxCaseKeys.EuService : TaxCaseKeys.IntraEuSupply), draft.Lines.Select(l => l.TaxCase));
            Assert.Equal(2, draft.Notes.Count);
            Assert.DoesNotContain(draft.Problems, p => p.Code == Unclear);
            await app.IssueAsync(admin, draft);
        }

        await AssertStatementAsync(admin, (RecapitulativeKind.Goods, 200m), (RecapitulativeKind.Service, 200m));
    }

    [DatabaseFact]
    public async Task Lines_added_and_taken_away_one_by_one_keep_the_proposal_right()
    {
        var admin = await StartAsync();
        var paris = await app.FrenchAsync(admin);
        var (goods, service) = (await ItemAsync(admin, ItemKind.Goods), await ItemAsync(admin, ItemKind.Service));
        var draft = await WriteAsync(admin, InvoicingDocuments.Invoice, paris, null);
        Assert.Equal(TaxCaseKeys.IntraEuSupply, draft.TaxCase);

        draft = await AddAsync(admin, draft, service);
        Assert.Equal(TaxCaseKeys.EuService, draft.TaxCase);
        draft = await AddAsync(admin, draft, goods);
        Assert.Equal([TaxCaseKeys.EuService, TaxCaseKeys.IntraEuSupply], draft.Lines.Select(l => l.TaxCase));

        // without the service only goods are left
        draft = await EditorAsync(admin, e => e.ChangeLineAsync(draft.Id, draft.Revision, new LineChange(LineChangeKind.Remove, draft.Lines[0].Id)));
        Assert.Equal((TaxCaseKeys.IntraEuSupply, null), (draft.TaxCase, draft.Lines[0].OwnTaxCase));
    }

    [DatabaseFact]
    public async Task A_case_chosen_by_hand_stays()
    {
        var admin = await StartAsync();
        var paris = await app.FrenchAsync(admin);
        var service = await ItemAsync(admin, ItemKind.Service);
        var draft = await WriteAsync(admin, InvoicingDocuments.Invoice, paris, null, service);

        // for the document, against what it sells: it is only said
        var chosen = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { TaxCase = TaxCaseKeys.IntraEuSupply }, draft.Revision));
        Assert.Equal(TaxCaseKeys.IntraEuSupply, chosen.TaxCase);
        Assert.False(Assert.Single(chosen.Problems, p => p.Code == Unclear).Blocking);
        chosen = await AddAsync(admin, chosen, service);
        Assert.Equal((TaxCaseKeys.IntraEuSupply, null), (chosen.TaxCase, chosen.Lines[1].OwnTaxCase));
        var saved = await app.DocsAsync(admin, d => d.UpdateAsync(chosen.Id, DocumentInputs.From(chosen) with { Subject = "Neu" }, chosen.Revision));
        Assert.Equal(TaxCaseKeys.IntraEuSupply, saved.TaxCase);

        // another case altogether, and one at the line
        var reverse = await WriteAsync(admin, InvoicingDocuments.Invoice, paris, d => d with { TaxCase = TaxCaseKeys.ReverseCharge }, service);
        Assert.Equal((TaxCaseKeys.ReverseCharge, null), (reverse.TaxCase, reverse.Lines[0].OwnTaxCase));
        var input = DocumentInputs.From(draft);
        var taxable = await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input with { Id = null, Lines = [input.Lines[0] with { Id = null, TaxCase = TaxCaseKeys.Taxable }] }));
        Assert.Equal((TaxCaseKeys.EuService, TaxCaseKeys.Taxable), (taxable.TaxCase, taxable.Lines[0].TaxCase));

        // the case fixed at the contact holds for whatever is sold
        var fixedCase = await app.CustomerAsync(admin, c => c with { Name = "Lyon Audio", Street = "Rue 1", PostalCode = "69001", City = "Lyon", Country = "FR", VatId = "FR40303265045", TaxCase = TaxCaseKeys.IntraEuSupply });
        var contact = await WriteAsync(admin, InvoicingDocuments.Invoice, fixedCase, null, service);
        Assert.Equal((TaxCaseKeys.IntraEuSupply, null), (contact.TaxCase, contact.Lines[0].OwnTaxCase));

        // also when the only line says the other one: a line without an item goes on following the contact
        input = DocumentInputs.From(contact);
        contact = await app.DocsAsync(admin, d => d.UpdateAsync(contact.Id, input with { Lines = [input.Lines[0] with { TaxCase = TaxCaseKeys.EuService }] }, contact.Revision));
        Assert.Equal((TaxCaseKeys.IntraEuSupply, TaxCaseKeys.EuService), (contact.TaxCase, contact.Lines[0].OwnTaxCase));
        contact = await EditorAsync(admin, e => e.ChangeLineAsync(contact.Id, contact.Revision, new LineChange(LineChangeKind.Add, Line: Line("Versand", 1m, 10m))));
        Assert.Equal([TaxCaseKeys.EuService, TaxCaseKeys.IntraEuSupply], contact.Lines.Select(l => l.TaxCase));
    }

    [DatabaseFact]
    public async Task A_line_without_an_item_is_asked_about()
    {
        var admin = await StartAsync();
        var paris = await app.FrenchAsync(admin);
        var (goods, service) = (await ItemAsync(admin, ItemKind.Goods), await ItemAsync(admin, ItemKind.Service));
        var free = Line("Reisekosten", 1m, 50m);

        var alone = await WriteAsync(admin, InvoicingDocuments.Invoice, paris, d => d with { Lines = [free] });
        Assert.Equal(TaxCaseKeys.IntraEuSupply, alone.TaxCase);
        var notice = Assert.Single(alone.Problems, p => p.Code == Unclear);
        Assert.Equal((false, "TaxCase", "Ware oder Leistung? Pr\u00fcfe den Steuerfall."), (notice.Blocking, notice.Field, notice.Text));

        // its tax does not change behind the back of the person when a service comes along; beside goods nobody is asked
        var beside = await AddAsync(admin, alone, service);
        Assert.Equal([TaxCaseKeys.IntraEuSupply, TaxCaseKeys.EuService], beside.Lines.Select(l => l.TaxCase));
        Assert.Contains(beside.Problems, p => p.Code == Unclear);
        Assert.DoesNotContain((await WriteAsync(admin, InvoicingDocuments.Invoice, paris, d => d with { Lines = [free] }, goods)).Problems, p => p.Code == Unclear);

        // chosen: nobody is asked again; at home nobody is asked at all
        var chosen = await app.DocsAsync(admin, d => d.UpdateAsync(alone.Id, DocumentInputs.From(alone) with { TaxCase = TaxCaseKeys.EuService }, beside.Revision));
        Assert.DoesNotContain(chosen.Problems, p => p.Code == Unclear);
        Assert.DoesNotContain((await WriteAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin), d => d with { Lines = [free] })).Problems, p => p.Code == Unclear);
    }

    [DatabaseFact]
    public async Task Another_contact_brings_the_cases_of_the_lines_too()
    {
        var admin = await StartAsync();
        var (paris, home, zurich) = (await app.FrenchAsync(admin), await app.CustomerAsync(admin), await SwissAsync(admin));
        var (goods, service) = (await ItemAsync(admin, ItemKind.Goods), await ItemAsync(admin, ItemKind.Service));
        var draft = await WriteAsync(admin, InvoicingDocuments.Invoice, paris, null, goods, service);

        foreach (var (contact, head, second) in new[] { (home, TaxCaseKeys.Taxable, TaxCaseKeys.Taxable), (zurich, TaxCaseKeys.Export, TaxCaseKeys.OutsideScope), (paris, TaxCaseKeys.IntraEuSupply, TaxCaseKeys.EuService) })
        {
            // as the page does it: the head of the new contact over the stored lines
            var before = DocumentInputs.From(draft);
            var applied = await EditorAsync(admin, e => e.ApplyContactAsync(InvoicingDocuments.Invoice, before, contact));
            draft = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, applied with { Lines = before.Lines }, draft.Revision));
            Assert.Equal([head, second], draft.Lines.Select(l => l.TaxCase));
            Assert.Equal(head, draft.TaxCase);
        }

        // a copy for another contact
        var copy = await EditorAsync(admin, e => e.PrepareAsync(InvoicingDocuments.Invoice, new PrepareInput(home, null, draft.Id)));
        Assert.Equal((TaxCaseKeys.Taxable, null), (copy.TaxCase, copy.Lines[1].TaxCase));
        copy = await EditorAsync(admin, e => e.PrepareAsync(InvoicingDocuments.Invoice, new PrepareInput(zurich, null, draft.Id)));
        Assert.Equal((TaxCaseKeys.Export, null, TaxCaseKeys.OutsideScope), (copy.TaxCase, copy.Lines[0].TaxCase, copy.Lines[1].TaxCase));

        // and for the same one: as it was
        copy = await EditorAsync(admin, e => e.PrepareAsync(InvoicingDocuments.Invoice, new PrepareInput(CopyOf: draft.Id)));
        Assert.Equal((TaxCaseKeys.IntraEuSupply, null, TaxCaseKeys.EuService), (copy.TaxCase, copy.Lines[0].TaxCase, copy.Lines[1].TaxCase));
    }

    [DatabaseFact]
    public async Task What_is_made_from_a_quote_or_an_order_keeps_the_cases()
    {
        var admin = await StartAsync();
        var paris = await app.FrenchAsync(admin);
        var (goods, service) = (await ItemAsync(admin, ItemKind.Goods), await ItemAsync(admin, ItemKind.Service));

        var quote = await WriteAsync(admin, SalesDocuments.Quote, paris, null, service);
        Assert.Equal(TaxCaseKeys.EuService, quote.TaxCase);
        quote = await app.ActAsync(admin, await app.ActAsync(admin, quote, QuoteActions.Send), QuoteActions.Accept);
        var order = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(SalesDocuments.Order, [quote.Id])));
        Assert.Equal((TaxCaseKeys.EuService, TaxCaseKeys.EuService), (order.TaxCase, order.Lines[0].TaxCase));
        order = await app.ActAsync(admin, order, OrderActions.Confirm);

        // an order of services and one of goods on one invoice
        var other = await app.ActAsync(admin, await WriteAsync(admin, SalesDocuments.Order, paris, null, goods), OrderActions.Confirm);
        Assert.Equal(TaxCaseKeys.IntraEuSupply, other.TaxCase);
        foreach (var sources in new[] { new[] { order, other }, [other, order] })
        {
            var both = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [.. sources.Select(s => s.Id)])));
            Assert.Equal(sources.Select(s => s.TaxCase), both.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.TaxCase));
            await app.AsAsync(admin, async sp =>
            {
                await sp.GetRequiredService<IDocuments>().DeleteDraftAsync(both.Id, both.Revision);
                return true;
            });
        }
    }

    [DatabaseFact]
    public async Task Austria_Switzerland_other_countries_and_purchases_follow_the_same_rule()
    {
        var cases = new (string Home, string Type, Func<BizActor, Task<Guid>> Partner, string Goods, string Service)[]
        {
            ("DE", InvoicingDocuments.Invoice, SwissAsync, TaxCaseKeys.Export, TaxCaseKeys.OutsideScope),
            ("AT", InvoicingDocuments.Invoice, a => app.FrenchAsync(a), TaxCaseKeys.IntraEuSupply, TaxCaseKeys.EuService),
            ("AT", SalesDocuments.Quote, SwissAsync, TaxCaseKeys.Export, TaxCaseKeys.OutsideScope),
            ("CH", InvoicingDocuments.Invoice, a => app.FrenchAsync(a), TaxCaseKeys.Export, TaxCaseKeys.OutsideScope),
            ("DE", PurchasingDocuments.Order, a => app.FrenchAsync(a), TaxCaseKeys.InputIntraEu, TaxCaseKeys.InputReverseCharge),
        };
        foreach (var (home, type, partner, forGoods, forService) in cases)
        {
            var admin = await StartAsync(home);
            var contact = await partner(admin);
            var (goods, service) = (await ItemAsync(admin, ItemKind.Goods), await ItemAsync(admin, ItemKind.Service));
            var where = home + " " + type;
            Assert.Equal((where, forGoods), (where, (await WriteAsync(admin, type, contact, null, goods)).TaxCase));
            Assert.Equal((where, forService), (where, (await WriteAsync(admin, type, contact, null, service)).TaxCase));
            var both = await WriteAsync(admin, type, contact, null, goods, service);
            Assert.Equal<string?[]>([where, forGoods, forGoods, forService], [where, both.TaxCase, .. both.Lines.Select(l => l.TaxCase)]);
        }
    }

    [DatabaseFact]
    public async Task The_api_gives_the_same_proposal()
    {
        var admin = await StartAsync();
        var paris = await app.FrenchAsync(admin);
        var (goods, service) = (await ItemAsync(admin, ItemKind.Goods), await ItemAsync(admin, ItemKind.Service));
        using var client = app.ClientAs(admin);

        var input = await client.PostJsonAsync<PrepareInput, DocumentInput>(Invoices + "/prepare", new PrepareInput(paris));
        var line = await client.PostJsonAsync<LineRequest, DocumentLineInput>(Invoices + "/line", new LineRequest(input, service, 1m));
        Assert.Equal(TaxCaseKeys.EuService, line.TaxCase);
        Assert.Equal(TaxCaseKeys.EuService, (await client.PostJsonAsync<DocumentInput, DocumentDto>(Invoices + "/calculate", input with { Lines = [line] })).TaxCase);
        Assert.Equal(TaxCaseKeys.EuService, (await client.PostJsonAsync<DocumentInput, DocumentDto>(Invoices, input with { Lines = [line] })).TaxCase);

        // a program that names no case at all
        var bare = new DocumentLineInput { Kind = DocumentLineKind.Item, Name = "Beratung", Quantity = 1m, UnitPrice = 100m, ItemId = service };
        var made = await client.PostJsonAsync<DocumentInput, DocumentDto>(Invoices, input with { TaxCase = null, Lines = [bare] });
        Assert.Equal((TaxCaseKeys.EuService, null), (made.TaxCase, made.Lines[0].OwnTaxCase));
        made = await client.PostJsonAsync<DocumentInput, DocumentDto>(Invoices, input with { TaxCase = null, Lines = [bare, bare with { ItemId = goods }] });
        Assert.Equal<string?[]>([TaxCaseKeys.IntraEuSupply, TaxCaseKeys.EuService, TaxCaseKeys.IntraEuSupply], [made.TaxCase, .. made.Lines.Select(l => l.TaxCase)]);
    }

    [DatabaseFact]
    public async Task Another_item_on_the_page_of_a_line_takes_its_case_along()
    {
        var admin = await StartAsync();
        var paris = await app.FrenchAsync(admin);
        var (goods, service) = (await ItemAsync(admin, ItemKind.Goods), await ItemAsync(admin, ItemKind.Service));
        var draft = await WriteAsync(admin, InvoicingDocuments.Invoice, paris, null, goods);
        using var client = app.ClientAs(admin);
        var url = "/invoicing/Invoices/Line?id=" + draft.Id + "&new=item";
        var fields = EditorForms.FormOf(await client.AssertPageAsync(url), "line-form");

        Assert.Equal(TaxCaseKeys.EuService, await TakenAsync(service));
        Assert.Equal(string.Empty, await TakenAsync(goods));
        Assert.Equal(TaxCaseKeys.EuService, await TakenAsync(service));

        // chosen at the line: no item changes it
        fields["Line.TaxCase"] = TaxCaseKeys.Taxable;
        Assert.Equal(TaxCaseKeys.Taxable, await TakenAsync(goods));
        Assert.Equal(TaxCaseKeys.Taxable, await TakenAsync(service));

        async Task<string> TakenAsync(Guid item)
        {
            fields["Line.ItemId"] = item.ToString("D");
            var (status, answer) = await client.PostForJsonAsync(url, fields, url + "&handler=Item");
            Assert.Equal(HttpStatusCode.OK, status);
            var line = answer.GetProperty("line");
            fields["Line.FilledBy"] = line.GetProperty("filledBy").GetString()!;
            return fields["Line.TaxCase"] = line.GetProperty("taxCase").GetString() ?? string.Empty;
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private async Task<BizActor> StartAsync(string country = "DE")
    {
        var company = await app.CompanyAsync("Leistung", country);
        if (country == "AT")
        {
            await app.MasterAsync(company, c => c with { PostalCode = "1010", City = "Wien", VatId = "ATU12345675" });
        }

        return TestActors.Admin(company);
    }

    private Task<T> EditorAsync<T>(BizActor actor, Func<IDocumentEditor, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<IDocumentEditor>()));

    private Task<Guid> SwissAsync(BizActor actor) =>
        app.CustomerAsync(actor, c => c with { Name = "Seeklang AG", Street = "Bahnhofstrasse 10", PostalCode = "8001", City = "Zuerich", Country = "CH" });

    private Task<Guid> ItemAsync(BizActor actor, ItemKind kind) => app.AsAsync(actor, async sp =>
        (await sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = kind == ItemKind.Goods ? "Verstaerker" : "Beratung", Kind = kind, SalesPrice = 100m })).Id);

    /// <summary>A draft as the editor writes it: the head with the contact first, then a line of each item; the lines of <paramref name="change"/> come before them.</summary>
    private async Task<DocumentDto> WriteAsync(BizActor actor, string type, Guid contact, Func<DocumentInput, DocumentInput>? change, params Guid[] items)
    {
        var input = await app.InputAsync(actor, type, contact) with { EInvoiceFormat = null };
        input = change?.Invoke(input) ?? input;
        foreach (var item in items)
        {
            var line = await EditorAsync(actor, e => e.ResolveLineAsync(type, input, item, 1m));
            input = input with { Lines = [.. input.Lines, line] };
        }

        return await app.DocsAsync(actor, d => d.CreateAsync(type, input));
    }

    /// <summary>One more line of <paramref name="item"/>, as the page of a line saves it.</summary>
    private async Task<DocumentDto> AddAsync(BizActor actor, DocumentDto draft, Guid item)
    {
        var line = await EditorAsync(actor, e => e.ResolveLineAsync(draft.TypeId, DocumentInputs.From(draft), item, 1m));
        return await EditorAsync(actor, e => e.ChangeLineAsync(draft.Id, draft.Revision, new LineChange(LineChangeKind.Add, Line: line)));
    }

    private async Task AssertStatementAsync(BizActor actor, params (RecapitulativeKind Kind, decimal Net)[] rows)
    {
        var statement = await app.StatementsAsync(actor, s => s.RecapitulativeAsync(May));
        Assert.Equal(rows, statement.Rows.Select(r => (r.Kind, r.Net)).OrderBy(r => r.Kind));
        var may = await app.ReturnAsync(actor, May);
        decimal Of(RecapitulativeKind kind) => rows.Where(r => r.Kind == kind).Sum(r => r.Net);
        Assert.Equal((Of(RecapitulativeKind.Goods), Of(RecapitulativeKind.Service)), (TaxFactory.Of(may, "41").Base, TaxFactory.Of(may, "21").Base));
    }
}
