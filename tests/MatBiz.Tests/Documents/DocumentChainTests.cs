using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents;

[Collection(DocumentsCollection.Name)]
public sealed class DocumentChainTests(DocumentsFactory app)
{
    [DatabaseFact]
    public async Task A_successor_takes_open_quantities_and_never_more()
    {
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var line = note.Lines[0].Id;

        var four = await Successor(company, TestDocumentsModule.Bill, [note.Id], (line, 4m));
        Assert.Equal((4m, line), (four.Lines[0].Quantity, four.Lines[0].SourceLineId!.Value));
        Assert.Equal(("Hafenkneipe", "Kai 1"), (four.Contact!.Name, four.BillingAddress!.Street));
        Assert.Equal((0m, 4m, 6m), Open(await OpenAsync(company, note.Id, TestDocumentsModule.Bill)));

        var tooMuch = await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [note.Id], (line, 7m)));
        Assert.Equal("quantity_exceeds_open", tooMuch.Code);

        // without lines the successor takes what is open
        var six = await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [note.Id])));
        Assert.Equal(6m, Assert.Single(six.Lines).Quantity);
        await app.IssueAsync(company, four);
        await app.IssueAsync(company, six);
        Assert.Equal((10m, 0m, 0m), Open(await OpenAsync(company, note.Id, TestDocumentsModule.Bill)));
        await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [note.Id]))));

        // taken through a type in between counts the same: 10 → order of 10 → bill of 4; then at most 6 straight from the note
        var other = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var otherLine = other.Lines[0].Id;
        var order = await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.OrderId, [other.Id])));
        Assert.Equal("TO-0001", order.Number);
        order = await app.IssueAsync(company, order);
        var fromOrder = await Successor(company, TestDocumentsModule.Bill, [order.Id], (order.Lines[0].Id, 4m));
        Assert.Equal((0m, 4m, 6m), Open(await OpenAsync(company, other.Id, TestDocumentsModule.Bill)));
        await app.IssueAsync(company, fromOrder);
        Assert.Equal((4m, 0m, 6m), Open(await OpenAsync(company, other.Id, TestDocumentsModule.Bill)));
        Assert.Equal("quantity_exceeds_open", (await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [other.Id], (otherLine, 7m)))).Code);
        await app.IssueAsync(company, await Successor(company, TestDocumentsModule.Bill, [other.Id], (otherLine, 6m)));

        // the order has 6 left of its own, but the note behind it has nothing: the smallest rest counts
        Assert.Equal(0m, Open(await OpenAsync(company, order.Id, TestDocumentsModule.Bill)).Open);
        Assert.Equal(0m, Open(await OpenAsync(company, other.Id, TestDocumentsModule.Bill)).Open);

        // a counter document gives the quantity back
        await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(fromOrder.Id, new CounterInput())));
        Assert.Equal((6m, 0m, 4m), Open(await OpenAsync(company, other.Id, TestDocumentsModule.Bill)));
    }

    [DatabaseFact]
    public async Task Sources_must_be_issued_allowed_and_alike()
    {
        var company = await app.CompanyAsync();
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 1m));
        Assert.Equal("source_not_issued", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [draft.Id]))))).Code);

        var bill = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Bill, (1m, 1m)));
        Assert.Equal("predecessor_not_allowed", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.OrderId, [bill.Id]))))).Code);

        var a = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 1m)) with { ContactId = Guid.NewGuid() })));
        var b = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 1m)) with { ContactId = Guid.NewGuid() })));
        Assert.Equal("sources_differ", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [a.Id, b.Id]))))).Code);
    }

    [DatabaseFact]
    public async Task The_chain_lists_predecessors_successors_and_counter_documents()
    {
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 10m)));
        var order = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.OrderId, [note.Id]))));
        var bill = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [order.Id]))));
        var correction = await app.DocsAsync(company, d => d.CreateCounterAsync(note.Id, new CounterInput([new CounterLineInput(note.Lines[0].Id, 1m)])));

        var ofNote = await app.DocsAsync(company, d => d.ChainAsync(note.Id));
        Assert.Empty(ofNote.Predecessors);
        Assert.Equal([order.Id, bill.Id], ofNote.Successors.Select(s => s.Id));
        var counter = Assert.Single(ofNote.Counters);
        Assert.Equal((correction.Id, DocumentKind.Correction, DocumentPhase.Draft, -11.90m), (counter.Id, counter.Kind, counter.Phase, counter.Gross));

        var ofBill = await app.DocsAsync(company, d => d.ChainAsync(bill.Id));
        Assert.Equal([order.Id, note.Id], ofBill.Predecessors.Select(p => p.Id));
        Assert.Equal((TestDocumentsModule.OrderId, order.Number, "confirmed", 119m), (ofBill.Predecessors[0].TypeId, ofBill.Predecessors[0].Number, ofBill.Predecessors[0].State, ofBill.Predecessors[0].Gross));
        Assert.Empty(ofBill.Successors);

        // a deleted draft leaves the chain
        await app.DocsAsync(company, async d =>
        {
            await d.DeleteDraftAsync(correction.Id, correction.Revision);
            return true;
        });
        Assert.Empty((await app.DocsAsync(company, d => d.ChainAsync(note.Id))).Counters);
    }

    [DatabaseFact]
    public async Task A_deduction_goes_to_the_successor_with_its_sign()
    {
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 100m), (-1m, 50m), (-4m, 5m)));
        Assert.Equal([10m, -1m, -4m], (await OpenAsync(company, note.Id, TestDocumentsModule.Bill)).Select(l => l.Open));

        // a part: 1 and -1 both mean one piece of the deduction; more than is open and the other sign of a normal line are refused
        var part = await Successor(company, TestDocumentsModule.Bill, [note.Id], (note.Lines[1].Id, -1m), (note.Lines[2].Id, 3m));
        Assert.Equal([-1m, -3m], part.Lines.Select(l => l.Quantity));
        Assert.Equal((-3m, -1m), (await OpenAsync(company, note.Id, TestDocumentsModule.Bill)).Where(l => l.LineId == note.Lines[2].Id).Select(l => (l.Drafted, l.Open)).Single());
        Assert.Equal("quantity_exceeds_open", (await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [note.Id], (note.Lines[2].Id, -2m)))).Code);
        Assert.Equal("invalid", (await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [note.Id], (note.Lines[0].Id, -2m)))).Code);

        // a line of the draft turned around is no deduction any more
        var turned = await app.DocsAsync(company, d => d.UpdateAsync(part.Id, DocumentsFactory.Input() with
        {
            Lines = [new DocumentLineInput { Id = part.Lines[0].Id, Name = "Position 2", Quantity = 1m, UnitPrice = 50m }],
        }, part.Revision));
        Assert.Contains(turned.Problems, p => p.Code == "quantity_exceeds_open");
        await app.DocsAsync(company, async d =>
        {
            await d.DeleteDraftAsync(turned.Id, turned.Revision);
            return true;
        });

        // without lines everything goes along, the deductions too
        var bill = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [note.Id]))));
        Assert.Equal([10m, -1m, -4m], bill.Lines.Select(l => l.Quantity));
        Assert.Equal((930m, 930m), (note.Totals.Net, bill.Totals.Net));
        Assert.All(await OpenAsync(company, note.Id, TestDocumentsModule.Bill), l => Assert.Equal(0m, l.Open));
    }

    [DatabaseFact]
    public async Task One_successor_never_takes_the_same_quantity_twice()
    {
        var company = await app.CompanyAsync();

        // 10 pieces, two orders of 5, a bill of 6 straight from the note: 4 are left, whatever the orders still have
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var line = note.Lines[0].Id;
        var one = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [note.Id], (line, 5m)));
        var two = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [note.Id], (line, 5m)));
        await app.IssueAsync(company, await Successor(company, TestDocumentsModule.Bill, [note.Id], (line, 6m)));
        var tooMuch = await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [one.Id, two.Id], (one.Lines[0].Id, 4m), (two.Lines[0].Id, 1m)));
        Assert.Equal("quantity_exceeds_open", tooMuch.Code);
        var both = await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [one.Id, two.Id])));
        Assert.Equal(4m, both.Lines.Sum(l => l.Quantity));
        Assert.Empty(both.Problems);

        // the note and the order made from it are the same 10 pieces
        var other = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var order = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.OrderId, [other.Id]))));
        var bill = await Successor(company, TestDocumentsModule.Bill, [other.Id, order.Id], (other.Lines[0].Id, 7m), (order.Lines[0].Id, 3m));
        Assert.Equal(10m, bill.Lines.Sum(l => l.Quantity));
        Assert.Empty(bill.Problems);

        // changed by hand to 7 and 7: each line alone would fit, both together do not
        var changed = await app.DocsAsync(company, d => d.UpdateAsync(bill.Id, DocumentsFactory.Input() with
        {
            Lines = [.. bill.Lines.Select(l => new DocumentLineInput { Id = l.Id, Name = l.Name, Quantity = 7m, UnitPrice = l.UnitPrice })],
        }, bill.Revision));
        Assert.Equal(bill.Lines[1].Id, Assert.Single(changed.Problems, p => p.Code == "quantity_exceeds_open").LineId);
        await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(company, changed));
    }

    [DatabaseFact]
    public async Task A_cancelled_source_bills_nothing_and_a_corrected_one_only_its_rest()
    {
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var draft = await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [note.Id])));
        await app.DocsAsync(company, d => d.TransitionAsync(note.Id, "withdraw", note.Revision, "Kunde sagt ab"));

        var problem = Assert.Single((await app.DocsAsync(company, d => d.GetAsync(draft.Id)))!.Problems);
        Assert.Equal(("source_cancelled", draft.Lines[0].Id, true), (problem.Code, problem.LineId!.Value, problem.Blocking));
        var refused = await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(company, draft));
        Assert.Equal("source_cancelled", Assert.Single(refused.Problems).Code);
        Assert.Equal(0m, Open(await OpenAsync(company, note.Id, TestDocumentsModule.Bill)).Open);

        // a correction, a draft of one too, takes its quantity from what is open
        var corrected = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var correction = await app.DocsAsync(company, d => d.CreateCounterAsync(corrected.Id, new CounterInput([new CounterLineInput(corrected.Lines[0].Id, 4m)])));
        Assert.Equal((0m, 0m, 6m), Open(await OpenAsync(company, corrected.Id, TestDocumentsModule.Bill)));
        await app.IssueAsync(company, correction);
        Assert.Equal((0m, 0m, 6m), Open(await OpenAsync(company, corrected.Id, TestDocumentsModule.Bill)));
        Assert.Equal(6m, (await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [corrected.Id])))).Lines.Single().Quantity);

        // what was delivered is billed, also when the order behind the delivery is cancelled later
        var ordered = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var delivered = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [ordered.Id], (ordered.Lines[0].Id, 5m)));
        await app.DocsAsync(company, d => d.TransitionAsync(ordered.Id, "withdraw", ordered.Revision, "Rest entfaellt"));
        var bill = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [delivered.Id]))));
        Assert.Equal(5m, bill.Lines.Single().Quantity);
    }

    [DatabaseFact]
    public async Task Sources_with_another_discount_or_another_buyer_are_not_merged()
    {
        var company = await app.CompanyAsync();
        var plain = await NoteAsync(company, DocumentsFactory.Input((1m, 1000m)));
        var tenPercent = await NoteAsync(company, DocumentsFactory.Input((1m, 1000m)) with { DiscountPercent = 10m });
        var discount = await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [tenPercent.Id, plain.Id]));
        Assert.Equal(("sources_differ", "doc.Error.SourcesDifferDiscount"), (discount.Code, discount.TextKey));

        var sameDiscount = await NoteAsync(company, DocumentsFactory.Input((1m, 1000m)) with { DiscountPercent = 10m });
        Assert.Equal(1800m, (await Successor(company, TestDocumentsModule.Bill, [tenPercent.Id, sameDiscount.Id])).Totals.Net);

        // no contact id: the names and addresses say who it is
        var meier = await NoteAsync(company, Input(name: "Meier", city: "Hamburg"));
        var schmidt = await NoteAsync(company, Input(name: "Schmidt", city: "Hamburg"));
        var moved = await NoteAsync(company, Input(name: "Meier", city: "Bremen"));
        var again = await NoteAsync(company, Input(name: "Meier", city: "Hamburg"));
        Assert.Equal("sources_differ", (await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [meier.Id, schmidt.Id]))).Code);
        Assert.Equal("sources_differ", (await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [meier.Id, moved.Id]))).Code);
        Assert.Equal(2, (await Successor(company, TestDocumentsModule.Bill, [meier.Id, again.Id])).Lines.Count);

        static DocumentInput Input(string name, string city)
        {
            var input = DocumentsFactory.Input((1m, 10m));
            return input with { Contact = input.Contact! with { Name = name }, BillingAddress = input.BillingAddress! with { Name = name, City = city } };
        }
    }

    [DatabaseFact]
    public async Task A_successor_keeps_the_date_of_supply_and_its_rate()
    {
        var company = await app.CompanyAsync();
        var december = await NoteAsync(company, Food(200m) with { SupplyDate = new DateOnly(2025, 12, 30) });
        Assert.Equal(38m, december.Totals.Tax);

        var bill = await Successor(company, TestDocumentsModule.Bill, [december.Id]);
        Assert.Equal((new DateOnly(2025, 12, 30), 19m, 38m), (bill.SupplyDate!.Value, bill.Lines[0].TaxPercent, bill.Totals.Tax));

        // several sources: from the first to the last day of supply; a source without one says nothing
        var first = await NoteAsync(company, DocumentsFactory.Input((1m, 10m)) with { SupplyDate = new DateOnly(2026, 5, 4), SupplyDateTo = new DateOnly(2026, 5, 20) });
        var second = await NoteAsync(company, DocumentsFactory.Input((1m, 10m)) with { SupplyDate = new DateOnly(2026, 5, 2) });
        var none = await NoteAsync(company, DocumentsFactory.Input((1m, 10m)));
        var merged = await Successor(company, TestDocumentsModule.Bill, [first.Id, second.Id, none.Id]);
        Assert.Equal((new DateOnly(2026, 5, 2), new DateOnly(2026, 5, 20)), (merged.SupplyDate!.Value, merged.SupplyDateTo!.Value));
        Assert.Null((await Successor(company, TestDocumentsModule.OrderId, [none.Id])).SupplyDate);

        // two supplies with another rate each do not fit into one document
        var january = await NoteAsync(company, Food(200m) with { SupplyDate = new DateOnly(2026, 1, 2) });
        Assert.Equal(14m, january.Totals.Tax);
        var other = await NoteAsync(company, Food(200m) with { SupplyDate = new DateOnly(2025, 12, 31) });
        Assert.Equal("sources_differ", (await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [other.Id, january.Id]))).Code);

        static DocumentInput Food(decimal price) => DocumentsFactory.Input() with
        {
            Lines = [new DocumentLineInput { Name = "Buffet", Quantity = 1m, UnitPrice = price, RateClass = TaxRateClasses.RestaurantFood }],
        };
    }

    [DatabaseFact]
    public async Task The_chain_shows_only_types_the_person_may_read()
    {
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 10m)));
        var order = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [note.Id]));
        Assert.True(await app.DocsAsync(company, d => d.HasSuccessorsAsync(note.Id)));
        Assert.False(await app.DocsAsync(company, d => d.HasSuccessorsAsync(order.Id)));
        var draft = await Successor(company, TestDocumentsModule.Bill, [order.Id]);
        Assert.False(await app.DocsAsync(company, d => d.HasSuccessorsAsync(order.Id)));
        var bill = await app.IssueAsync(company, draft);

        var reader = TestActors.Person(company, TestDocumentsModule.Read);
        var chain = await app.AsAsync(reader, sp => sp.GetRequiredService<IDocuments>().ChainAsync(note.Id));
        Assert.Equal(order.Id, Assert.Single(chain.Successors).Id);
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(reader, sp => sp.GetRequiredService<IDocuments>().OpenQuantitiesAsync(note.Id, TestDocumentsModule.Bill)))).Code);
        var unknown = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(reader, sp => sp.GetRequiredService<IDocuments>().OpenQuantitiesAsync(note.Id, "test.nothing")));
        Assert.Equal(("not_found", "target"), (unknown.Code, unknown.Field));

        // a check of a module needs the truth: whether there is a bill, not which one
        Assert.True(await app.AsAsync(reader, sp => sp.GetRequiredService<IDocuments>().HasSuccessorsAsync(order.Id)));
        await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(bill.Id, new CounterInput())));
        Assert.False(await app.DocsAsync(company, d => d.HasSuccessorsAsync(order.Id)));
    }

    [DatabaseFact]
    public async Task A_successor_takes_only_the_line_fields_its_type_knows()
    {
        var company = await app.CompanyAsync();
        var black = new Dictionary<string, JsonElement> { ["color"] = JsonSerializer.SerializeToElement("black") };
        var note = await NoteAsync(company, DocumentsFactory.Input() with { Lines = [new DocumentLineInput { Name = "Lautsprecher", Quantity = 2m, UnitPrice = 100m, Fields = black }] });
        Assert.Equal("black", note.Lines[0].Fields["color"].GetString());

        Assert.Empty((await Successor(company, TestDocumentsModule.Bill, [note.Id])).Lines[0].Fields);
        Assert.Equal("black", (await app.DocsAsync(company, d => d.CreateCounterAsync(note.Id, new CounterInput()))).Lines[0].Fields["color"].GetString());
    }

    [DatabaseFact]
    public async Task A_discount_as_an_amount_goes_to_the_successors_and_adds_up()
    {
        var company = await app.CompanyAsync();

        // the quote of the mockup: 6545.24 less a discount gives 6480.00, and so does the order
        var quote = await NoteAsync(company, DocumentsFactory.Input((1m, 5500.20m)) with { DiscountAmount = 54.82m, DiscountLabel = "Treue" });
        Assert.Equal(6480m, quote.Totals.Gross);
        var order = await Successor(company, TestDocumentsModule.OrderId, [quote.Id]);
        Assert.Equal((54.82m, "Treue", 6480m), (order.DiscountAmount!.Value, order.DiscountLabel, order.Totals.Gross));

        // three parts of 350.00 less 10.00: by the value of what is taken, the last part takes the rest
        var note = await NoteAsync(company, DocumentsFactory.Input((3m, 100m), (1m, 50m)) with { DiscountAmount = 10m });
        var (records, cable) = (note.Lines[0].Id, note.Lines[1].Id);
        var first = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.Bill, [note.Id], (records, 1m)));
        var second = await Successor(company, TestDocumentsModule.Bill, [note.Id], (records, 1m));
        var last = await Successor(company, TestDocumentsModule.Bill, [note.Id]);
        Assert.Equal((2.86m, 2.86m, 4.28m), (first.DiscountAmount!.Value, second.DiscountAmount!.Value, last.DiscountAmount!.Value));
        Assert.Equal(note.Totals.Net, first.Totals.Net + second.Totals.Net + last.Totals.Net);
        Assert.Equal([records, cable], last.Lines.Select(l => l.SourceLineId!.Value));

        // the first part is cancelled: its share is open again with its quantity
        await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(first.Id, new CounterInput())));
        Assert.Equal(2.86m, (await Successor(company, TestDocumentsModule.Bill, [note.Id])).DiscountAmount);

        // several sources: the discounts add up while they stay on the same rate, and are refused when the tax would change
        var a = await NoteAsync(company, DocumentsFactory.Input((1m, 100m)) with { DiscountAmount = 5m });
        var b = await NoteAsync(company, DocumentsFactory.Input((1m, 200m)));
        var merged = await Successor(company, TestDocumentsModule.Bill, [a.Id, b.Id]);
        Assert.Equal((5m, 295m), (merged.DiscountAmount!.Value, merged.Totals.Net));
        var c = await NoteAsync(company, DocumentsFactory.Input((1m, 100m)) with { DiscountAmount = 10m });
        var reduced = await NoteAsync(company, DocumentsFactory.Input() with { Lines = [new DocumentLineInput { Name = "Buch", Quantity = 1m, UnitPrice = 100m, RateClass = TaxRateClasses.Reduced }] });
        var differ = await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [c.Id, reduced.Id]));
        Assert.Equal(("sources_differ", "doc.Error.SourcesDifferDiscount"), (differ.Code, differ.TextKey));
    }

    [DatabaseFact]
    public async Task A_document_and_one_made_from_it_grant_an_amount_discount_once()
    {
        var company = await app.CompanyAsync();

        // 10 x 100.00 less 100.00, an order of 5 with its share of 50.00, one bill from both: the discount is the one of the note, whatever comes first
        foreach (var orderFirst in new[] { true, false })
        {
            var (note, order) = await PairAsync();
            var bill = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.Bill, orderFirst ? [order.Id, note.Id] : [note.Id, order.Id]));
            Assert.Equal((10m, 100m, 900m, 1071m), (bill.Lines.Sum(l => l.Quantity), bill.DiscountAmount!.Value, bill.Totals.Net, bill.Totals.Gross));

            var (otherNote, otherOrder) = await PairAsync();
            var halves = await Successor(company, TestDocumentsModule.Bill, orderFirst ? [otherOrder.Id, otherNote.Id] : [otherNote.Id, otherOrder.Id], (otherNote.Lines[0].Id, 5m), (otherOrder.Lines[0].Id, 5m));
            Assert.Equal((2, 100m, 900m), (halves.Lines.Count, halves.DiscountAmount!.Value, halves.Totals.Net));
        }

        // a part of both: each share by its value, the rest of the discount goes with the rest of the quantity
        var (partNote, partOrder) = await PairAsync();
        var part = await Successor(company, TestDocumentsModule.Bill, [partNote.Id, partOrder.Id], (partOrder.Lines[0].Id, 4m), (partNote.Lines[0].Id, 3m));
        Assert.Equal((70m, 630m), (part.DiscountAmount!.Value, part.Totals.Net));
        var rest = await Successor(company, TestDocumentsModule.Bill, [partOrder.Id, partNote.Id]);
        Assert.Equal((3m, 30m, 270m), (rest.Lines.Sum(l => l.Quantity), rest.DiscountAmount!.Value, rest.Totals.Net));

        // two orders and what is left of the note, in thirds: 3.33 + 3.33 + 3.34
        var thirds = await NoteAsync(company, DocumentsFactory.Input((3m, 100m)) with { DiscountAmount = 10m });
        var one = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [thirds.Id], (thirds.Lines[0].Id, 1m)));
        var two = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [thirds.Id], (thirds.Lines[0].Id, 1m)));
        Assert.Equal(10m, (await Successor(company, TestDocumentsModule.Bill, [one.Id, two.Id, thirds.Id])).DiscountAmount);

        // the deduction was ordered alone: the discount of the bill is never more than the one of the note
        var minus = await NoteAsync(company, DocumentsFactory.Input((10m, 100m), (-1m, 900m)) with { DiscountAmount = 10m });
        var deduction = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [minus.Id], (minus.Lines[1].Id, 1m)));
        var both = await Successor(company, TestDocumentsModule.Bill, [deduction.Id, minus.Id]);
        Assert.Equal((10m, 90m), (both.DiscountAmount!.Value, both.Totals.Net));

        async Task<(DocumentDto Note, DocumentDto Order)> PairAsync()
        {
            var note = await NoteAsync(company, DocumentsFactory.Input((10m, 100m)) with { DiscountAmount = 100m });
            var order = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [note.Id], (note.Lines[0].Id, 5m)));
            Assert.Equal((900m, 50m), (note.Totals.Net, order.DiscountAmount!.Value));
            return (note, order);
        }
    }

    [DatabaseFact]
    public async Task What_a_correction_took_back_takes_its_share_of_the_discount_with_it()
    {
        var company = await app.CompanyAsync();
        var note = await NoteAsync(company, DocumentsFactory.Input((10m, 100m)) with { DiscountAmount = 100m });
        var correction = await app.DocsAsync(company, d => d.CreateCounterAsync(note.Id, new CounterInput([new CounterLineInput(note.Lines[0].Id, 6m)])));
        Assert.Equal(-540m, correction.Totals.Net);

        // 4 of 10 are left with 40.00 of the discount, the correction a draft or issued
        var draft = await Successor(company, TestDocumentsModule.Bill, [note.Id]);
        Assert.Equal((4m, 40m, 360m), (draft.Lines[0].Quantity, draft.DiscountAmount!.Value, draft.Totals.Net));
        await app.DocsAsync(company, async d =>
        {
            await d.DeleteDraftAsync(draft.Id, draft.Revision);
            return true;
        });
        await app.IssueAsync(company, correction);
        var bill = await Successor(company, TestDocumentsModule.Bill, [note.Id]);
        Assert.Equal((4m, 40m, 360m), (bill.Lines[0].Quantity, bill.DiscountAmount!.Value, bill.Totals.Net));
    }

    [DatabaseFact]
    public async Task Sources_are_merged_only_when_every_rate_holds_at_the_common_date_of_supply()
    {
        var company = await app.CompanyAsync();
        var december = await NoteAsync(company, Line(TaxRateClasses.Standard, 100m) with { SupplyDate = new DateOnly(2025, 12, 30) });
        var january = await NoteAsync(company, Line(TaxRateClasses.RestaurantFood, 200m) with { SupplyDate = new DateOnly(2026, 1, 5) });
        var undated = await NoteAsync(company, Line(TaxRateClasses.RestaurantFood, 200m) with { DocumentDate = new DateOnly(2026, 1, 5) });
        Assert.Equal((19m, 14m, 14m), (december.Totals.Tax, january.Totals.Tax, undated.Totals.Tax));

        // no class is in both, but the food would get the rate of December
        await DifferAsync(december.Id, january.Id);
        await DifferAsync(january.Id, december.Id);
        await DifferAsync(december.Id, undated.Id);

        // the same rate on both days does not mind the turn of the year; without any date of supply the date of the bill decides
        var standard = await NoteAsync(company, Line(TaxRateClasses.Standard, 200m) with { SupplyDate = new DateOnly(2026, 1, 5) });
        var merged = await Successor(company, TestDocumentsModule.Bill, [december.Id, standard.Id]);
        Assert.Equal((new DateOnly(2025, 12, 30), new DateOnly(2026, 1, 5), 57m), (merged.SupplyDate!.Value, merged.SupplyDateTo!.Value, merged.Totals.Tax));
        var old = await NoteAsync(company, Line(TaxRateClasses.RestaurantFood, 100m) with { DocumentDate = new DateOnly(2025, 12, 30) });
        Assert.Equal((19m, 21m), (old.Totals.Tax, (await Successor(company, TestDocumentsModule.Bill, [old.Id, undated.Id])).Totals.Tax));

        async Task DifferAsync(params Guid[] sources)
        {
            var differ = await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, sources));
            Assert.Equal(("sources_differ", "doc.Error.SourcesDiffer"), (differ.Code, differ.TextKey));
        }

        static DocumentInput Line(string rateClass, decimal price) => DocumentsFactory.Input() with
        {
            Lines = [new DocumentLineInput { Name = "Position", Quantity = 1m, UnitPrice = price, RateClass = rateClass }],
        };
    }

    [DatabaseFact]
    public async Task What_is_left_after_a_correction_is_billed_once_whatever_the_way()
    {
        var company = await app.CompanyAsync();

        // 10 pieces, 4 of them ordered, 6 taken back: 4 are left, straight from the note or through the order
        var (note, order) = await CorrectedAsync();
        var bill = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.Bill, [note.Id]));
        Assert.Equal(4m, bill.Lines.Single().Quantity);
        Assert.Equal(0m, Open(await OpenAsync(company, order.Id, TestDocumentsModule.Bill)).Open);
        Assert.Equal("quantity_exceeds_open", (await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [order.Id], (order.Lines[0].Id, 1m)))).Code);

        // the other way round, and both in one bill
        (note, order) = await CorrectedAsync();
        await app.IssueAsync(company, await Successor(company, TestDocumentsModule.Bill, [order.Id]));
        Assert.Equal(0m, Open(await OpenAsync(company, note.Id, TestDocumentsModule.Bill)).Open);
        foreach (var noteFirst in new[] { true, false })
        {
            (note, order) = await CorrectedAsync();
            var both = await Successor(company, TestDocumentsModule.Bill, noteFirst ? [note.Id, order.Id] : [order.Id, note.Id]);
            Assert.Equal((4m, 0), (both.Lines.Sum(l => l.Quantity), both.Problems.Count));
        }

        // a draft from before the correction is refused at the issue
        note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        order = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [note.Id], (note.Lines[0].Id, 4m)));
        var draft = await Successor(company, TestDocumentsModule.Bill, [note.Id, order.Id], (note.Lines[0].Id, 4m), (order.Lines[0].Id, 4m));
        Assert.Empty(draft.Problems);
        await TakeBackAsync(note, 6m);
        var refused = await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(company, draft));
        Assert.Equal(("quantity_exceeds_open", draft.Lines[1].Id), (Assert.Single(refused.Problems).Code, refused.Problems[0].LineId!.Value));

        async Task<(DocumentDto Note, DocumentDto Order)> CorrectedAsync()
        {
            var issued = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
            var made = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [issued.Id], (issued.Lines[0].Id, 4m)));
            await TakeBackAsync(issued, 6m);
            return (issued, made);
        }

        async Task TakeBackAsync(DocumentDto document, decimal quantity) =>
            await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(document.Id, new CounterInput([new CounterLineInput(document.Lines[0].Id, quantity)]))));
    }

    [DatabaseFact]
    public async Task What_was_delivered_is_billed_when_everything_before_it_is_taken_back()
    {
        var company = await app.CompanyAsync();

        // note 10, order 10, slip 5; the order and the note are taken back whole: the 5 of the slip are billed, not more
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var order = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [note.Id]));
        var slip = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.Slip, [order.Id], (order.Lines[0].Id, 5m)));
        await CancelAsync(order);
        await CancelAsync(note);
        Assert.Equal(5m, Open(await OpenAsync(company, slip.Id, TestDocumentsModule.Bill)).Open);
        await app.IssueAsync(company, await Successor(company, TestDocumentsModule.Bill, [slip.Id]));
        Assert.Equal(0m, Open(await OpenAsync(company, slip.Id, TestDocumentsModule.Bill)).Open);

        // 3 were billed from an order that was taken back later: they do not count against the other order
        var other = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var one = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [other.Id], (other.Lines[0].Id, 5m)));
        var two = await app.IssueAsync(company, await Successor(company, TestDocumentsModule.OrderId, [other.Id], (other.Lines[0].Id, 5m)));
        await app.IssueAsync(company, await Successor(company, TestDocumentsModule.Bill, [one.Id], (one.Lines[0].Id, 3m)));
        await CancelAsync(one);
        await CancelAsync(other);
        Assert.Equal(0m, Open(await OpenAsync(company, one.Id, TestDocumentsModule.Bill)).Open);
        Assert.Equal(5m, (await app.IssueAsync(company, await Successor(company, TestDocumentsModule.Bill, [two.Id]))).Lines.Single().Quantity);

        async Task CancelAsync(DocumentDto document) =>
            await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(document.Id, new CounterInput())));
    }

    /// <summary>An issued note.</summary>
    private async Task<DocumentDto> NoteAsync(long company, DocumentInput input) =>
        await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, input)));

    private Task<DocumentDto> Successor(long company, string type, IReadOnlyList<Guid> sources, params (Guid Line, decimal Quantity)[] lines) =>
        app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(type, sources, [.. lines.Select(l => new SuccessorLineInput(l.Line, l.Quantity))])));

    private Task<IReadOnlyList<DocumentOpenQuantity>> OpenAsync(long company, Guid document, string target) =>
        app.DocsAsync(company, d => d.OpenQuantitiesAsync(document, target));

    private static (decimal Taken, decimal Drafted, decimal Open) Open(IReadOnlyList<DocumentOpenQuantity> lines)
    {
        var line = Assert.Single(lines);
        return (line.Taken, line.Drafted, line.Open);
    }
}
