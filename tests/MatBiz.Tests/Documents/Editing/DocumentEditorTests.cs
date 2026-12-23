using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Sample;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Documents.Editing;

/// <summary>The help of the editor in the business layer (<see cref="IDocumentEditor"/>, V-05) with a real database and fake readers of contacts and items.</summary>
[Collection(EditorCollection.Name)]
public sealed class DocumentEditorTests(EditorFactory app)
{
    private const string Type = SampleModule.DocumentNote;
    private const string Order = EditorTestModule.OrderId;

    [DatabaseFact]
    public async Task Applying_a_contact_copies_addresses_person_and_terms_and_suggests_the_tax_case()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);

        // a customer in Hamburg: default billing address of its kind, another shipping address, a main person, 14 days
        var hamburg = Guid.NewGuid();
        var billing = new ContactAddressRef(Guid.NewGuid(), AddressKind.Billing, "Buchhaltung", null, "Kontorweg 1", "20095", "Hamburg", "DE", true);
        var shipping = new ContactAddressRef(Guid.NewGuid(), AddressKind.Shipping, "Lager S\u00fcd", null, "Hafenstra\u00dfe 4", "28197", "Bremen", "DE", true);
        var jana = new ContactPersonRef(Guid.NewGuid(), "Jana Wolf", "Einkauf", null, "wolf@haendler.example", null, true);
        var tom = new ContactPersonRef(Guid.NewGuid(), "Tom Berg", "Technik", null, "berg@haendler.example", null, false);
        app.Probe.Contacts[hamburg] = new ContactSnapshot(hamburg, "K-10001", "H\u00e4ndler Nord", "GmbH", null, "info@haendler.example", "de", true, null, null, null, null, 30, null, "haendler", billing, shipping);
        app.Probe.Persons[hamburg] = [jana, tom];

        var input = await app.EditorAsync(admin, e => e.NewAsync(Type, new DocumentDefaults(ValidDays: 30)));
        Assert.Equal(DateOnly.FromDateTime(BizFactory.Start.UtcDateTime), input.DocumentDate);
        Assert.Equal(input.DocumentDate!.Value.AddDays(30), input.ValidUntil);
        Assert.Equal(14, input.PaymentTermDays); // the default term of the company

        var applied = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, input, hamburg));
        Assert.Equal(hamburg, applied.ContactId);
        Assert.Equal(("K-10001", "H\u00e4ndler Nord", "Jana Wolf", "wolf@haendler.example"), (applied.Contact!.Number, applied.Contact.Name, applied.Contact.ContactPerson, applied.Contact.Email));
        Assert.Equal(("Buchhaltung", "Kontorweg 1", "Hamburg"), (applied.BillingAddress!.Name, applied.BillingAddress.Street, applied.BillingAddress.City));
        Assert.Equal(("Lager S\u00fcd", "Bremen"), (applied.ShippingAddress!.Name, applied.ShippingAddress.City));
        Assert.Equal((30, 0m), (applied.PaymentTermDays, applied.CashDiscountPercent));
        Assert.Equal(TaxCaseKeys.Taxable, applied.TaxCase);

        // another person, chosen by hand
        var withTom = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, input, hamburg, tom.AppId));
        Assert.Equal("Tom Berg", withTom.Contact!.ContactPerson);

        // only the main address: it is the billing address, the goods go there too
        var single = Guid.NewGuid();
        var main = new ContactAddressRef(null, null, "Caf\u00e9 Elbblick", null, "Elbchaussee 211", "22605", "Hamburg", "DE", true);
        app.Probe.Contacts[single] = new ContactSnapshot(single, "K-10057", "Caf\u00e9 Elbblick", null, null, null, null, true, null, null, null, null, 14, null, null, main, main);
        var cafe = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, input, single));
        Assert.Equal("Elbchaussee 211", cafe.BillingAddress!.Street);
        Assert.Null(cafe.ShippingAddress);
        Assert.Equal((14, 0m), (cafe.PaymentTermDays, cafe.CashDiscountPercent));

        // a business in France with a VAT id: intra-community supply (the company has a VAT id)
        var lyon = Guid.NewGuid();
        var paris = new ContactAddressRef(null, null, "Bistro Lyon", null, "Rue de la Paix 1", "69001", "Lyon", "FR", true);
        app.Probe.Contacts[lyon] = new ContactSnapshot(lyon, "K-10077", "Bistro Lyon", null, null, null, "en", true, "FR40303265045", null, null, null, null, null, null, paris, paris);
        var french = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, input, lyon));
        Assert.Equal(TaxCaseKeys.IntraEuSupply, french.TaxCase);
        Assert.Equal(("FR", "FR40303265045", "en"), (french.Contact!.Country, french.Contact.VatId, french.Language));

        // the contact's own tax case wins over the suggestion
        var own = Guid.NewGuid();
        app.Probe.Contacts[own] = new ContactSnapshot(own, "K-10078", "Export Ltd", null, null, null, null, true, null, null, null, null, null, TaxCaseKeys.Export, null, paris with { Country = "US" }, paris with { Country = "US" });
        Assert.Equal(TaxCaseKeys.Export, (await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, input, own))).TaxCase);

        // nothing was saved
        Assert.Equal(0, (await app.DocsAsync(admin, d => d.ListAsync(new DocumentQuery(Type)))).Total);
    }

    [DatabaseFact]
    public async Task A_line_takes_text_unit_and_price_from_the_item_and_a_typed_price_wins()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, foil) = Prices();

        async Task<decimal> PriceAsync(Guid contact, decimal quantity, decimal? typed = null) =>
            (await app.EditorAsync(admin, e => e.ResolveLineAsync(Type, new DocumentInput { ContactId = contact }, foil, quantity, typed))).UnitPrice;

        Assert.Equal(15m, await PriceAsync(walkIn, 1m));
        Assert.Equal(13m, await PriceAsync(walkIn, 10m));
        Assert.Equal(12m, await PriceAsync(dealer, 1m));
        Assert.Equal(12m, await PriceAsync(dealer, 50m));
        Assert.Equal(9.5m, await PriceAsync(dealer, 1m, 9.5m));

        var line = await app.EditorAsync(admin, e => e.ResolveLineAsync(Type, new DocumentInput { ContactId = walkIn, PriceMode = PriceMode.Gross }, foil, 2m));
        Assert.Equal((DocumentLineKind.Item, foil, "A-00500", "Stretchfolie", "Rolle", "standard", 2m), (line.Kind, line.ItemId, line.ItemNumber, line.Name, line.Unit, line.RateClass, line.Quantity));
        Assert.Equal(17.85m, line.UnitPrice); // 15 net in gross
        Assert.Equal(string.Empty, line.PriceSource); // the sales price: no hint, but the editor's

        var missing = await Assert.ThrowsAsync<Contracts.BizException>(() => app.EditorAsync(admin, e => e.ResolveLineAsync(Type, new DocumentInput(), Guid.NewGuid(), 1m)));
        Assert.Equal(("not_found", "ItemId"), (missing.Code, missing.Field));
    }

    [DatabaseFact]
    public async Task A_price_source_wins_by_specificity_or_by_lowest_price()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, foil) = Prices();
        app.Probe.ContactPrices[(walkIn, foil)] = 16m;
        app.Probe.ContactPrices[(dealer, foil)] = 11m;

        async Task<DocumentLineInput> LineAsync(Guid contact) =>
            await app.EditorAsync(admin, e => e.ResolveLineAsync(Type, new DocumentInput { ContactId = contact }, foil, 1m));

        // specific (the default): the contract of the contact wins, even when it is higher
        var specific = await LineAsync(walkIn);
        Assert.Equal((16m, "Rahmenvertrag"), (specific.UnitPrice, specific.PriceSource));
        Assert.Equal(11m, (await LineAsync(dealer)).UnitPrice);

        // lowest: the item's 15 beats the contract's 16
        await app.SetPriceRuleAsync(company, DocumentEditor.PriceRuleLowest);
        var lowest = await LineAsync(walkIn);
        Assert.Equal((15m, string.Empty), (lowest.UnitPrice, lowest.PriceSource));
        Assert.Equal(11m, (await LineAsync(dealer)).UnitPrice);

        // without a price of the source it is what the item gives, under either rule
        var stranger = Guid.NewGuid();
        app.Probe.Contacts[stranger] = Contact(stranger, "K-2", null);
        Assert.Equal(15m, (await LineAsync(stranger)).UnitPrice);
        await app.SetPriceRuleAsync(company, DocumentEditor.PriceRuleSpecific);
        Assert.Equal(15m, (await LineAsync(stranger)).UnitPrice);

        // the rule alone
        PriceOffer O(decimal price, PriceSpecificity specificity) => new(price, "s", "l", specificity);
        Assert.Equal(12m, DocumentEditor.Choose([O(10m, PriceSpecificity.General), O(13m, PriceSpecificity.Group), O(12m, PriceSpecificity.Group)], "specific")!.Price);
        Assert.Equal(10m, DocumentEditor.Choose([O(10m, PriceSpecificity.General), O(13m, PriceSpecificity.Contact)], "lowest")!.Price);
        Assert.Null(DocumentEditor.Choose([], null));
    }

    [DatabaseFact]
    public async Task Switching_the_price_mode_refetches_untouched_prices_and_keeps_typed_ones()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, _, foil) = Prices();
        var untouched = Guid.NewGuid();
        var typed = Guid.NewGuid();
        var input = new DocumentInput
        {
            ContactId = walkIn,
            Lines =
            [
                new DocumentLineInput { Id = untouched, ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 15m },
                new DocumentLineInput { Id = typed, ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 9.50m },
                new DocumentLineInput { Name = "Anfahrt", Quantity = 1m, UnitPrice = 40m },
                new DocumentLineInput { Kind = DocumentLineKind.Text, Name = "Ein Text" },
            ],
        };

        var result = await app.EditorAsync(admin, e => e.SwitchPriceModeAsync(Type, input, PriceMode.Gross));
        Assert.Equal(PriceMode.Gross, result.Input.PriceMode);
        Assert.Equal([17.85m, 9.50m, 40m, 0m], result.Input.Lines.Select(l => l.UnitPrice));
        Assert.All(result.Input.Lines, l => Assert.NotNull(l.Id));
        Assert.Equal(2, result.Kept.Count);
        Assert.Contains(typed, result.Kept);
        Assert.Contains(result.Input.Lines[2].Id!.Value, result.Kept);
        Assert.DoesNotContain(untouched, result.Kept);

        // and back: the item's price again, the typed one stays
        var back = await app.EditorAsync(admin, e => e.SwitchPriceModeAsync(Type, result.Input, PriceMode.Net));
        Assert.Equal([15m, 9.50m, 40m, 0m], back.Input.Lines.Select(l => l.UnitPrice));
    }

    [DatabaseFact]
    public async Task A_copy_has_no_number_and_todays_date()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var original = await app.DocsAsync(admin, d => d.CreateAsync(Type, EditorFactory.Mockup() with
        {
            DocumentDate = new DateOnly(2026, 5, 2),
            ValidUntil = new DateOnly(2026, 6, 1),
            Subject = "Beschallung",
        }));
        var issued = await app.DocsAsync(admin, d => d.TransitionAsync(original.Id, "issue", original.Revision));
        Assert.NotNull(issued.Number);

        var copy = await app.EditorAsync(admin, e => e.CopyAsync(original.Id));
        var today = DateOnly.FromDateTime(BizFactory.Start.UtcDateTime);
        Assert.Null(copy.Id);
        Assert.Null(copy.Revision);
        Assert.Equal(today, copy.DocumentDate);
        Assert.Equal(today.AddDays(30), copy.ValidUntil);
        Assert.Equal(("Beschallung", 7), (copy.Subject, copy.Lines.Count));
        Assert.All(copy.Lines, l => Assert.Null(l.Id));

        var draft = await app.DocsAsync(admin, d => d.CreateAsync(Type, copy));
        Assert.Null(draft.Number);
        Assert.Equal(DocumentPhase.Draft, draft.Phase);
        Assert.Equal(issued.Totals.Gross, draft.Totals.Gross);
        Assert.Empty(draft.Lines.Select(l => l.Id).Intersect(issued.Lines.Select(l => l.Id)));

        // prepare does the same, and only for a document of the type
        var prepared = await app.EditorAsync(admin, e => e.PrepareAsync(Type, new PrepareInput(CopyOf: original.Id)));
        Assert.Equal(today, prepared.DocumentDate);
    }

    [DatabaseFact]
    public async Task The_margin_needs_the_right_for_purchase_prices()
    {
        var company = await app.CompanyAsync();
        var item = Guid.NewGuid();
        app.Probe.Items[item] = new FakeItem("A-00600", "Verst\u00e4rker", "Stk", "standard", 100m, 60m);
        var input = new DocumentInput
        {
            Lines =
            [
                new DocumentLineInput { ItemId = item, Name = "Verst\u00e4rker", Quantity = 2m, UnitPrice = 100m },
                new DocumentLineInput { Name = "Anfahrt", Quantity = 1m, UnitPrice = 50m },
            ],
        };

        var margin = await app.EditorAsync(TestActors.Admin(company), e => e.MarginAsync(Type, input));
        Assert.Equal(new DocumentMarginDto(250m, 120m, 130m, 52.0m), margin);

        var person = TestActors.Person(company, SampleModule.NotesRead, SampleModule.NotesWrite);
        Assert.Null(await app.EditorAsync(person, e => e.MarginAsync(Type, input)));
        var buyer = TestActors.Person(company, SampleModule.NotesRead, SampleModule.NotesWrite, Contracts.Items.ItemRights.PurchasePrices);
        Assert.NotNull(await app.EditorAsync(buyer, e => e.MarginAsync(Type, input)));

        // without a line of an item there is no margin
        Assert.Null(await app.EditorAsync(TestActors.Admin(company), e => e.MarginAsync(Type, input with { Lines = [input.Lines[1]] })));
    }

    [DatabaseFact]
    public async Task An_item_without_a_purchase_price_is_no_profit()
    {
        // V-05-logic-11: two items at 1000.00, purchase prices 900 and none: it said 1100.00 and 55 %
        var company = await app.CompanyAsync();
        var (known, unknown) = (Guid.NewGuid(), Guid.NewGuid());
        app.Probe.Items[known] = new FakeItem("A-00800", "Mit EK", "Stk", "standard", 1000m, 900m);
        app.Probe.Items[unknown] = new FakeItem("A-00801", "Ohne EK", "Stk", "standard", 1000m, null);
        DocumentLineInput Line(Guid item) => new() { ItemId = item, Name = "X", Quantity = 1m, UnitPrice = 1000m, RateClass = "standard" };

        var margin = await app.EditorAsync(TestActors.Admin(company), e => e.MarginAsync(Type, new DocumentInput { Lines = [Line(known), Line(unknown), Line(Guid.NewGuid())] }));
        Assert.Equal((900m, 2), (margin!.Cost, margin.MissingCost));
        Assert.Null(await app.EditorAsync(TestActors.Admin(company), e => e.MarginAsync(Type, new DocumentInput { Lines = [Line(unknown)] })));
    }

    [DatabaseFact]
    public async Task The_same_contact_changes_only_the_person()
    {
        // V-05-logic-5: choosing a person reset the tax case and the term the person had set by hand
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var id = Guid.NewGuid();
        var address = new ContactAddressRef(null, null, "Nord", null, "Weg 1", "20095", "Hamburg", "DE", true);
        var tom = new ContactPersonRef(Guid.NewGuid(), "Tom Berg", null, null, "berg@nord.example", null, false);
        app.Probe.Contacts[id] = new ContactSnapshot(id, "K-30", "Nord GmbH", null, null, "info@nord.example", "de", true, null, null, null, null, 30, null, null, address, address);
        app.Probe.Persons[id] = [tom];

        var applied = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, new DocumentInput(), id));
        var changed = applied with { TaxCase = TaxCaseKeys.Export, PaymentTermDays = 14, CashDiscountPercent = 2m, CashDiscountDays = 7, Language = "en" };
        var person = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, changed, id, tom.AppId));
        Assert.Equal(("Tom Berg", "berg@nord.example"), (person.Contact!.ContactPerson, person.Contact.Email));
        Assert.Equal((TaxCaseKeys.Export, 14, 2m, 7, "en"), (person.TaxCase, person.PaymentTermDays, person.CashDiscountPercent, person.CashDiscountDays, person.Language));
        Assert.Equal("Tom Berg", person.BillingAddress!.ContactPerson);
    }

    [DatabaseFact]
    public async Task Switching_the_price_mode_keeps_a_line_whose_item_is_gone()
    {
        // V-05-logic-6: it threw not_found
        var company = await app.CompanyAsync();
        var line = new DocumentLineInput { Id = Guid.NewGuid(), ItemId = Guid.NewGuid(), Name = "Weg", Quantity = 1m, UnitPrice = 15m };
        var result = await app.EditorAsync(TestActors.Admin(company), e => e.SwitchPriceModeAsync(Type, new DocumentInput { Lines = [line] }, PriceMode.Gross));
        Assert.Equal((PriceMode.Gross, 15m), (result.Input.PriceMode, result.Input.Lines[0].UnitPrice));
        Assert.Equal([line.Id!.Value], result.Kept);
    }

    [DatabaseFact]
    public async Task Prices_of_the_item_follow_quantity_contact_and_date_and_a_typed_one_stays()
    {
        // V-05-logic-3: a later change of quantity or contact kept the old price
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, foil) = Prices();
        var input = new DocumentInput
        {
            ContactId = walkIn,
            Lines =
            [
                new DocumentLineInput { ItemId = foil, Name = "Stretchfolie", Quantity = 10m, UnitPrice = 15m, PriceSource = string.Empty },
                new DocumentLineInput { ItemId = foil, Name = "Stretchfolie", Quantity = 10m, UnitPrice = 9.5m },
                new DocumentLineInput { ItemId = Guid.NewGuid(), Name = "Weg", Quantity = 1m, UnitPrice = 7m, PriceSource = string.Empty },
            ],
        };

        var tier = await app.EditorAsync(admin, e => e.RepriceAsync(Type, input));
        Assert.Equal([13m, 9.5m, 7m], tier.Lines.Select(l => l.UnitPrice));
        Assert.Equal(("Sonderpreis", (string?)null, (string?)null), (tier.Lines[0].PriceSource, tier.Lines[1].PriceSource, tier.Lines[2].PriceSource));

        var group = await app.EditorAsync(admin, e => e.RepriceAsync(Type, tier with { ContactId = dealer }));
        Assert.Equal([12m, 9.5m, 7m], group.Lines.Select(l => l.UnitPrice));

        // a stored draft knows no source: a price that is what the item gives counts as the item's
        var stored = input with { Lines = [input.Lines[0] with { PriceSource = null, UnitPrice = 13m }, input.Lines[1]] };
        var recognised = await app.EditorAsync(admin, e => e.RepriceAsync(Type, stored, recognise: true));
        Assert.Equal(("Sonderpreis", (string?)null), (recognised.Lines[0].PriceSource, recognised.Lines[1].PriceSource));
    }

    [DatabaseFact]
    public async Task An_item_without_a_price_is_marked()
    {
        // V-05-logic-10: no price and free were the same 0.00
        var company = await app.CompanyAsync();
        var item = Guid.NewGuid();
        app.Probe.Items[item] = new FakeItem("A-00900", "Ohne Preis", "Stk", "standard", null, null);
        var line = await app.EditorAsync(TestActors.Admin(company), e => e.ResolveLineAsync(Type, new DocumentInput(), item, 1m));
        Assert.Equal((true, 0m, (string?)null), (line.PriceMissing, line.UnitPrice, line.PriceSource));
        var typed = await app.EditorAsync(TestActors.Admin(company), e => e.ResolveLineAsync(Type, new DocumentInput(), item, 1m, 0m));
        Assert.False(typed.PriceMissing);
    }

    [DatabaseFact]
    public async Task One_line_is_added_changed_moved_and_removed_against_the_revision()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(Type, EditorFactory.Mockup() with { Lines = [], DiscountAmount = null }));
        DocumentLineInput Line(string name, decimal quantity) => new() { Name = name, Quantity = quantity, UnitPrice = 10m, RateClass = "standard" };
        Task<DocumentDto> ChangeAsync(DocumentDto document, LineChange change) => app.EditorAsync(admin, e => e.ChangeLineAsync(document.Id, document.Revision, change));

        var one = await ChangeAsync(draft, new LineChange(LineChangeKind.Add, Line: Line("A", 2m)));
        Assert.Equal((1, 23.8m), (one.Lines.Count, one.Totals.Gross));
        var two = await ChangeAsync(one, new LineChange(LineChangeKind.Add, Line: Line("B", 1m), To: 0));
        Assert.Equal(["B", "A"], two.Lines.Select(l => l.Name));
        var a = two.Lines[1].Id;
        var changed = await ChangeAsync(two, new LineChange(LineChangeKind.Change, a, Line("A", 3m)));
        Assert.Equal((a, 30m), (changed.Lines[1].Id, changed.Lines[1].Amount));
        var moved = await ChangeAsync(changed, new LineChange(LineChangeKind.Move, a, To: 0));
        Assert.Equal(["A", "B"], moved.Lines.Select(l => l.Name));
        var removed = await ChangeAsync(moved, new LineChange(LineChangeKind.Remove, moved.Lines[1].Id));
        Assert.Equal(["A"], removed.Lines.Select(l => l.Name));
        Assert.Equal(35.7m, removed.Totals.Gross);

        // an old revision is a conflict and changes nothing; a line that is not there is named
        await Assert.ThrowsAsync<Contracts.BizConflictException>(() => ChangeAsync(moved, new LineChange(LineChangeKind.Remove, a)));
        var missing = await Assert.ThrowsAsync<Contracts.BizException>(() => ChangeAsync(removed, new LineChange(LineChangeKind.Remove, Guid.NewGuid())));
        Assert.Equal(("not_found", "LineId"), (missing.Code, missing.Field));
        Assert.Single((await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Lines);
    }

    [DatabaseFact]
    public async Task The_prices_of_the_items_follow_contact_and_date_of_the_head()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, foil) = Prices();
        var before = new DocumentInput
        {
            ContactId = walkIn,
            DocumentDate = new DateOnly(2026, 12, 1),
            Lines =
            [
                new DocumentLineInput { Id = Guid.NewGuid(), ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 15m },
                new DocumentLineInput { Id = Guid.NewGuid(), ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 9.5m },
                new DocumentLineInput { Id = Guid.NewGuid(), Kind = DocumentLineKind.Text, Name = "Ein Text" },
            ],
        };

        var dealt = await app.EditorAsync(admin, e => e.FollowPricesAsync(Type, before, before with { ContactId = dealer }));
        Assert.Equal([12m, 9.5m, 0m], dealt.Input.Lines.Select(l => l.UnitPrice));
        Assert.Equal([before.Lines[0].Id!.Value], dealt.Changed);

        // nothing changed in the head: nothing follows
        var same = await app.EditorAsync(admin, e => e.FollowPricesAsync(Type, before, before with { Subject = "x" }));
        Assert.Empty(same.Changed);
        Assert.Equal([15m, 9.5m, 0m], same.Input.Lines.Select(l => l.UnitPrice));
    }

    [DatabaseFact]
    public async Task A_line_with_a_source_keeps_its_agreed_price()
    {
        // V-05-kernel-1: a partial invoice of an order at 13.00 for 10 pieces put the list price 15.00 in
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, foil) = Prices();
        var order = await app.OrderAsync(admin, foil, 13m, 10m);
        var stored = DocumentInputs.From(order);
        var input = stored with { ContactId = walkIn, DocumentDate = new DateOnly(2026, 12, 30) };
        var line = input.Lines.Single();
        Assert.Equal(foil, line.ItemId);

        var opened = await app.EditorAsync(admin, e => e.RepriceAsync(Order, input, recognise: true));
        Assert.Equal(("aus dem Vorg\u00e4nger", 13m), (opened.Lines[0].PriceSource, opened.Lines[0].UnitPrice));
        var partial = await app.EditorAsync(admin, e => e.RepriceAsync(Order, input with { Lines = [line with { Quantity = 4m, PriceSource = string.Empty }] }));
        Assert.Equal(13m, partial.Lines[0].UnitPrice);

        var other = await app.EditorAsync(admin, e => e.FollowPricesAsync(Order, input, input with { ContactId = dealer, DocumentDate = new DateOnly(2027, 1, 4) }));
        Assert.Equal((13m, 0), (other.Input.Lines[0].UnitPrice, other.Changed.Count));

        // the same for somebody who writes orders but may not read the document before: nothing tells them, and nothing changes the price (V-06)
        var clerk = TestActors.Person(company, EditorTestModule.OrdersRead, EditorTestModule.OrdersWrite);
        Assert.Empty((await app.DocsAsync(clerk, d => d.ChainAsync(order.Id))).Predecessors);
        var theirs = await app.EditorAsync(clerk, e => e.RepriceAsync(Order, input with { Lines = [line with { Quantity = 4m, PriceSource = string.Empty }] }));
        Assert.Equal((string.Empty, 13m), (theirs.Lines[0].PriceSource, theirs.Lines[0].UnitPrice));
        var looked = await app.EditorAsync(clerk, e => e.RepriceAsync(Order, input, recognise: true));
        Assert.Equal((string.Empty, 13m), (looked.Lines[0].PriceSource, looked.Lines[0].UnitPrice));
        var moved = await app.EditorAsync(clerk, e => e.FollowPricesAsync(Order, input, input with { ContactId = dealer, DocumentDate = new DateOnly(2027, 1, 4) }));
        Assert.Equal((13m, 0), (moved.Input.Lines[0].UnitPrice, moved.Changed.Count));

        // another item in the line has its own price for them as well
        var swapped = await app.EditorAsync(clerk, e => e.RepriceAsync(Order, input with { Lines = [line with { ItemId = Other(), Quantity = 4m, PriceSource = string.Empty }] }));
        Assert.Equal(20m, swapped.Lines[0].UnitPrice);

        // only the price mode converts it, with the percent the core decides for the line
        var gross = await app.EditorAsync(admin, e => e.SwitchPriceModeAsync(Order, input, PriceMode.Gross));
        Assert.Equal(15.47m, gross.Input.Lines[0].UnitPrice);
    }

    /// <summary>An item at 20.00.</summary>
    private Guid Other()
    {
        var id = Guid.NewGuid();
        app.Probe.Items[id] = new FakeItem("A-00100", "Alt", "Stk", "standard", 20m, null);
        return id;
    }

    [DatabaseFact]
    public async Task An_agreed_price_is_converted_with_the_tax_decision_of_the_core()
    {
        // V-05c-1: the agreed price was converted with the domestic 19 % although the core decides 0 % (intra-EU, small business) or 20 % (OSS)
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (_, _, foil) = Prices();
        var input = DocumentInputs.From(await app.OrderAsync(admin, foil, 1000m));
        var business = new DocumentPartyDto { Name = "Client", Country = "FR", IsBusiness = true, VatId = "FR40303265045" };
        foreach (var taxCase in new[] { "intra-eu-supply", "small-business" })
        {
            var zero = input with { TaxCase = taxCase, Contact = business };
            var gross = await app.EditorAsync(admin, e => e.SwitchPriceModeAsync(Order, zero, PriceMode.Gross));
            Assert.Equal((1000m, 0), (gross.Input.Lines.Single().UnitPrice, gross.Kept.Count));
            Assert.Equal(1000m, (await app.DocsAsync(admin, d => d.CalculateAsync(Order, gross.Input))).Totals.Gross);

            // the prices that follow the head take the same decision
            var followed = await app.EditorAsync(admin, e => e.FollowPricesAsync(Order, zero, zero with { PriceMode = PriceMode.Gross }));
            Assert.Equal(1000m, followed.Input.Lines.Single().UnitPrice);
        }

        // the one-stop shop: the rate of the partner's country (20 % in France)
        var oss = input with { TaxCase = "oss", Contact = business with { IsBusiness = false, VatId = null } };
        var toFrance = await app.EditorAsync(admin, e => e.SwitchPriceModeAsync(Order, oss, PriceMode.Gross));
        Assert.Equal(1200m, toFrance.Input.Lines.Single().UnitPrice);
        Assert.Equal(1200m, (await app.DocsAsync(admin, d => d.CalculateAsync(Order, toFrance.Input))).Totals.Gross);

        // a day the core has no rate for: the line keeps its price and is named
        var early = input with { DocumentDate = new DateOnly(2019, 6, 1), SupplyDate = new DateOnly(2019, 6, 1) };
        var kept = await app.EditorAsync(admin, e => e.SwitchPriceModeAsync(Order, early, PriceMode.Gross));
        Assert.Equal((1000m, 1), (kept.Input.Lines.Single().UnitPrice, kept.Kept.Count));
    }

    [DatabaseFact]
    public async Task A_line_with_another_item_than_its_source_line_has_the_price_of_that_item()
    {
        // V-05c-3: item B in a line of an order of item A kept B's tier price 13.00 as "agreed" at 4 pieces (15.00)
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, foil) = Prices();
        var a = Guid.NewGuid();
        app.Probe.Items[a] = new FakeItem("A-00100", "Alt", "Stk", "standard", 20m, null);
        var input = DocumentInputs.From(await app.OrderAsync(admin, a, 18m, 10m)) with { ContactId = walkIn };
        var line = input.Lines.Single() with { ItemId = foil, Quantity = 4m, UnitPrice = 13m, PriceSource = string.Empty };

        var repriced = await app.EditorAsync(admin, e => e.RepriceAsync(Order, input with { Lines = [line] }));
        Assert.Equal(15m, repriced.Lines[0].UnitPrice);
        Assert.NotEqual("aus dem Vorg\u00e4nger", repriced.Lines[0].PriceSource);

        // stored with item B, it follows contact and date like any price of an item
        var stored = input with { Lines = [line with { Quantity = 1m, UnitPrice = 15m, PriceSource = null }] };
        var followed = await app.EditorAsync(admin, e => e.FollowPricesAsync(Order, stored, stored with { ContactId = dealer }));
        Assert.Equal(12m, followed.Input.Lines[0].UnitPrice);

        // with the item of its source line it is agreed again
        var back = await app.EditorAsync(admin, e => e.RepriceAsync(Order, input, recognise: true));
        Assert.Equal(("aus dem Vorg\u00e4nger", 18m), (back.Lines[0].PriceSource, back.Lines[0].UnitPrice));
    }

    [DatabaseFact]
    public async Task The_first_contact_fills_only_what_is_untouched()
    {
        // V-05c-4: the first contact of a document set the company's 14 days and dropped a typed due date and Leitweg-ID
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, _) = Prices();
        var typed = new DocumentInput { PaymentTermDays = 30, DueDate = new DateOnly(2027, 1, 31), BuyerReference = "04011000-1" };
        var first = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, typed, walkIn));
        Assert.Equal((30, (DateOnly?)new DateOnly(2027, 1, 31), "04011000-1"), (first.PaymentTermDays, first.DueDate, first.BuyerReference));

        // untouched (the company's default) it takes the contact's
        app.Probe.Contacts[dealer] = app.Probe.Contacts[dealer] with { PaymentTermDays = 30 };
        var fresh = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, new DocumentInput { PaymentTermDays = 14 }, dealer));
        Assert.Equal(30, fresh.PaymentTermDays);

        // another contact always brings its own (A to B; A, cleared, B: Another_contact_always_brings_its_terms_and_drops_the_due_date)
        var other = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, first, dealer));
        Assert.Equal((30, (DateOnly?)null, (string?)null), (other.PaymentTermDays, other.DueDate, other.BuyerReference));
    }

    [DatabaseFact]
    public async Task A_price_that_is_only_the_contact_s_is_named_when_the_contact_changes()
    {
        // V-05-kernel-9: the dealer's 12.00 stayed with a walk-in customer without a word
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, _) = Prices();
        var dealerOnly = Guid.NewGuid();
        app.Probe.Items[dealerOnly] = new FakeItem("A-00510", "Nur Handel", "Stk", "standard", null, null, (1m, 12m, "haendler"));
        var line = new DocumentLineInput { Id = Guid.NewGuid(), ItemId = dealerOnly, Name = "Nur Handel", Quantity = 1m, UnitPrice = 12m };
        var input = new DocumentInput { ContactId = dealer, Lines = [line] };
        var followed = await app.EditorAsync(admin, e => e.FollowPricesAsync(Type, input, input with { ContactId = walkIn }));
        Assert.Equal([line.Id!.Value], followed.Missing);
        Assert.Equal(12m, followed.Input.Lines[0].UnitPrice);
    }

    [DatabaseFact]
    public async Task A_copy_for_another_contact_takes_its_prices_and_not_the_leitweg_id()
    {
        // V-05-kernel-4, V-05-kernel-5: the dealer's prices and authority A's Leitweg-ID went to the copy for B
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, foil) = Prices();
        app.Probe.Contacts[dealer] = app.Probe.Contacts[dealer] with { BuyerReference = "04011000-12345-03" };
        app.Probe.Contacts[walkIn] = app.Probe.Contacts[walkIn] with { BuyerReference = "991-12345-67" };
        var forDealer = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, new DocumentInput { EInvoiceFormat = EInvoiceFormat.XRechnung }, dealer));
        var original = await app.DocsAsync(admin, d => d.CreateAsync(Type, forDealer with
        {
            Lines = [new DocumentLineInput { ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 12m, RateClass = "standard" }],
        }));
        Assert.Equal("04011000-12345-03", original.BuyerReference);

        var copy = await app.EditorAsync(admin, e => e.PrepareAsync(Type, new PrepareInput(walkIn, null, original.Id)));
        Assert.Equal(15m, copy.Lines.Single().UnitPrice);
        var stored = await app.DocsAsync(admin, d => d.CreateAsync(Type, copy));
        Assert.Equal("991-12345-67", stored.BuyerReference);
    }

    [DatabaseFact]
    public async Task Another_contact_always_brings_its_terms_and_drops_the_due_date()
    {
        // V-05-logic-8: the 60 days of the contact before stayed; with terms of its own the due date of the contact before stayed. A cleared picker
        // sets the company's terms on the page (DocumentReviewTests.Only_another_contact_brings_new_terms_and_e_mail_for_invoices); the first contact of
        // a document keeps what was typed (The_first_contact_fills_only_what_is_untouched)
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, dealer, _) = Prices();
        var ofA = new DocumentInput { ContactId = Guid.NewGuid(), PaymentTermDays = 60, CashDiscountPercent = 3m, CashDiscountDays = 10, DueDate = new DateOnly(2027, 1, 31) };
        var plain = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, ofA, walkIn));
        Assert.Equal((14, 0m, 0, (DateOnly?)null), (plain.PaymentTermDays, plain.CashDiscountPercent, plain.CashDiscountDays, plain.DueDate));
        app.Probe.Contacts[dealer] = app.Probe.Contacts[dealer] with { PaymentTermDays = 30 };
        var own = await app.EditorAsync(admin, e => e.ApplyContactAsync(Type, plain with { DueDate = new DateOnly(2027, 1, 31) }, dealer));
        Assert.Equal((30, (DateOnly?)null), (own.PaymentTermDays, own.DueDate));
    }

    [DatabaseFact]
    public async Task A_change_of_a_text_line_alone_raises_the_revision()
    {
        // V-05-kernel-10: a draft with only text lines kept its revision, so a second person overwrote the first
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(Type, new DocumentInput { Lines = [new DocumentLineInput { Kind = DocumentLineKind.Text, Name = "A" }] }));
        var text = draft.Lines.Single().Id;
        var first = await app.EditorAsync(admin, e => e.ChangeLineAsync(draft.Id, draft.Revision, new LineChange(LineChangeKind.Change, text, new DocumentLineInput { Kind = DocumentLineKind.Text, Name = "B" })));
        Assert.True(first.Revision > draft.Revision);
        await Assert.ThrowsAsync<Contracts.BizConflictException>(() =>
            app.EditorAsync(admin, e => e.ChangeLineAsync(draft.Id, draft.Revision, new LineChange(LineChangeKind.Change, text, new DocumentLineInput { Kind = DocumentLineKind.Text, Name = "C" }))));
        Assert.Equal("B", (await app.DocsAsync(admin, d => d.GetAsync(draft.Id)))!.Lines.Single().Name);
    }

    [DatabaseFact]
    public async Task A_day_without_a_tax_rate_is_no_price_and_no_error()
    {
        // V-05-kernel-7: the item refuses to convert a price on a day without a rate; the line keeps its own
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (walkIn, _, foil) = Prices();
        var line = new DocumentLineInput { Id = Guid.NewGuid(), ItemId = foil, Name = "Stretchfolie", Quantity = 1m, UnitPrice = 17.85m, RateClass = "standard" };
        var input = new DocumentInput { ContactId = walkIn, PriceMode = PriceMode.Gross, DocumentDate = new DateOnly(2026, 12, 1), Lines = [line] };
        var old = input with { DocumentDate = new DateOnly(2020, 12, 1) };
        var followed = await app.EditorAsync(admin, e => e.FollowPricesAsync(Type, input, old));
        Assert.Equal(17.85m, followed.Input.Lines[0].UnitPrice);
        Assert.Equal(17.85m, (await app.EditorAsync(admin, e => e.RepriceAsync(Type, old, recognise: true))).Lines[0].UnitPrice);
        Assert.Equal(17.85m, (await app.EditorAsync(admin, e => e.FollowPricesAsync(Type, old, input))).Input.Lines[0].UnitPrice);
    }

    /// <summary>A customer without a group, a dealer (group <c>haendler</c>) and the foil of generation 2's <c>PriceTiersTests</c>.</summary>
    private (Guid WalkIn, Guid Dealer, Guid Foil) Prices()
    {
        var (walkIn, dealer, foil) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        app.Probe.Contacts[walkIn] = Contact(walkIn, "K-1", null);
        app.Probe.Contacts[dealer] = Contact(dealer, "K-3", "haendler");
        app.Probe.Items[foil] = new FakeItem("A-00500", "Stretchfolie", "Rolle", "standard", 15m, 9m, (10m, 13m, null), (1m, 12m, "haendler"), (1m, 5m, "abgelaufen"));
        return (walkIn, dealer, foil);
    }

    private static ContactSnapshot Contact(Guid id, string number, string? group)
    {
        var address = new ContactAddressRef(null, null, number, null, "Weg 1", "20095", "Hamburg", "DE", true);
        return new ContactSnapshot(id, number, "Kunde " + number, null, null, null, null, true, null, null, null, null, null, null, group, address, address);
    }
}
