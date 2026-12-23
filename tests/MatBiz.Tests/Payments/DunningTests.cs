using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Todos;
using MatBiz.Payments.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Todos;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Payments;

/// <summary>The dunning run: what it proposes, what it writes when a person confirms it, what of it stays out, and what a letter says.</summary>
[Collection(PaymentsCollection.Name)]
public sealed class DunningTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task The_dunning_run_proposes_and_dunns_only_what_was_confirmed()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var first = await app.CustomerAsync(admin, c => c with { Name = "Anker GmbH" });
        var second = await app.CustomerAsync(admin, c => c with { Name = "Boje GmbH" });
        var old = await app.OverdueAsync(admin, first, 30);
        var newer = await app.OverdueAsync(admin, first, 10, Line("Kabel", 1m, 100m));
        var young = await app.OverdueAsync(admin, first, 6); // the first level waits seven days
        var other = await app.OverdueAsync(admin, second, 7);
        await app.InvoiceForAsync(admin, second, null);
        await app.DispatchAsync();

        var proposal = await app.DunAsync(admin, d => d.ProposeAsync());
        Assert.Equal(["Anker GmbH", "Boje GmbH"], proposal.Contacts.Select(c => c.ContactName));
        Assert.Equal([old.Number, newer.Number], proposal.Contacts[0].Items.Select(i => i.DocumentNumber));
        Assert.Equal((1, "Zahlungserinnerung", 357m, 0m, 0m, 357m, Today.AddDays(7)), Figures(proposal.Contacts[0]));
        Assert.Contains((await ProposeAsync(admin, Today.AddDays(1))).Contacts[0].Items, i => i.DocumentNumber == young.Number);

        // looking writes nothing
        Assert.Equal(0, (await NoticesAsync(admin)).Total);
        Assert.All(await LevelsOfAsync(admin, old.Id, newer.Id, young.Id, other.Id), l => Assert.Equal(0, l));

        // one of three confirmed: one letter, and the invoice shows its level
        var chosen = new DunningSelection([proposal.Contacts[0].Items[0].ItemId], proposal.AsOf);
        var run = await app.DunAsync(admin, d => d.RunAsync(chosen));
        var notice = Assert.Single(run.Notices);
        Assert.Equal(("MA-2026-0001", 238m, "Zahlungserinnerung", DunningMailState.None, Today), (notice.Number, notice.Total, notice.LevelName, notice.Mail, notice.Date));
        Assert.Empty(run.LeftOut);
        Assert.Equal([1, 0, 0, 0], await LevelsOfAsync(admin, old.Id, newer.Id, young.Id, other.Id));
        await app.DispatchAsync();
        Assert.Equal((238m, 1), (await app.BalanceAsync(admin, old.Id)) is var b ? (b.Open, b.DunningLevel) : default);
        using (var client = app.ClientAs(admin))
        {
            var row = (await client.GetJsonAsync<PageResult<Contracts.Invoicing.InvoiceListItem>>(Api + "invoices?q=" + old.Number)).Items[0];
            Assert.Equal("Zahlungserinnerung", row.DunningName);
        }

        var told = Assert.Single(await EventsAsync(company));
        Assert.Equal((notice.Id, notice.Number, (Guid?)first, 238m, 238m), (told.NoticeId, told.Number, told.ContactAppId, told.Open, told.Total));
        Assert.Equal([old.Id], told.Invoices);

        // the same confirmation once more writes nothing and says what is dunned already
        var again = await app.DunAsync(admin, d => d.RunAsync(chosen));
        Assert.Empty(again.Notices);
        Assert.Equal([old.Number!], again.LeftOut);
        Assert.Equal([newer.Number], (await app.DunAsync(admin, d => d.ProposeAsync())).Contacts[0].Items.Select(i => i.DocumentNumber));

        // a proposal of yesterday is looked at again first, and an empty one is no run
        Assert.Equal("outdated", await CodeAsync(() => app.DunAsync(admin, d => d.RunAsync(chosen with { AsOf = Today.AddDays(-1) }))));
        Assert.Equal("required", await CodeAsync(() => app.DunAsync(admin, d => d.RunAsync(new DunningSelection([])))));
        Assert.Equal("item_not_found", await CodeAsync(() => app.DunAsync(admin, d => d.RunAsync(new DunningSelection([Guid.NewGuid()])))));
        Assert.Equal(1, (await NoticesAsync(admin)).Total);
    }

    [DatabaseFact]
    public async Task A_blocked_item_is_never_proposed()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        var one = await app.OverdueAsync(admin, contact, 20);
        var two = await app.OverdueAsync(admin, contact, 10);
        var item = (await app.ItemOfAsync(admin, one.Id)).Item.Id;
        var other = (await app.ItemOfAsync(admin, two.Id)).Item.Id;

        await app.ItemsAsync(admin, i => i.SetBlockAsync(item, new DunningBlockInput(true, Today.AddDays(5), "Reklamation")));
        Assert.Equal([two.Number], await NumbersAsync(Today));
        Assert.Equal([two.Number], await NumbersAsync(Today.AddDays(5)));
        Assert.Equal([one.Number, two.Number], await NumbersAsync(Today.AddDays(6)));

        // the whole contact, set after a person saw the proposal: confirming it dunns nothing
        await app.ItemsAsync(admin, i => i.SetContactBlockAsync(contact, new DunningBlockInput(true, null, "Ratenzahlung")));
        Assert.Empty(await NumbersAsync(Today));
        var run = await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item, other])));
        Assert.Empty(run.Notices);
        Assert.Equal([one.Number!, two.Number!], run.LeftOut);

        await app.ItemsAsync(admin, i => i.SetContactBlockAsync(contact, new DunningBlockInput(false)));
        Assert.Equal([two.Number], await NumbersAsync(Today));

        async Task<List<string?>> NumbersAsync(DateOnly day) => [.. (await ProposeAsync(admin, day)).Contacts.SelectMany(c => c.Items).Select(i => i.DocumentNumber)];
    }

    [DatabaseFact]
    public async Task A_notice_raises_the_level_and_carries_fee_and_interest()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        await app.SetPaymentsAsync(company, (PaymentsModule.InterestKey, "10"));
        var levels = await app.DunAsync(admin, d => d.LevelsAsync());
        await app.DunAsync(admin, d => d.SaveLevelsAsync([levels.Levels[0] with { Fee = 5m, ChargeInterest = true, PaymentDays = 10 }, .. levels.Levels.Skip(1)], levels.Revision));
        var contact = await app.CustomerAsync(admin, c => c with { Name = "Hotel Seeblick GmbH" });
        var invoice = await app.OverdueAsync(admin, contact, 73, Line("Anlage", 1m, 1000m)); // 1,190.00; 10 % for 73 of 365 days are 23.80
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;

        var id = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])))).Notices).Id;
        var notice = (await app.DunAsync(admin, d => d.NoticeAsync(id)))!;
        Assert.Equal((1190m, 5m, 23.80m, 1218.80m, Today.AddDays(10)), (notice.Open, notice.Fee, notice.Interest, notice.Total, notice.PayUntil));
        Assert.Equal((23.80m, 1), (Assert.Single(notice.Items).Interest, notice.Items[0].Level));

        // fee and interest stand on the letter only: the invoice stays what it was
        var after = await app.AgreeAsync(admin, invoice.Id);
        Assert.Equal((1190m, 1), (after.Open, after.Item.DunningLevel));
        Assert.Equal(notice.Number, Assert.Single(after.Notices).Number);

        // the PDF is stored with the letter: the same bytes whenever it is opened
        Assert.True(notice.HasPdf);
        var pdf = (await app.DunAsync(admin, d => d.NoticePdfAsync(id)))!;
        Assert.Equal((notice.Number + ".pdf", "application/pdf"), (pdf.FileName, pdf.ContentType));
        var text = TextOf(pdf.Content);
        foreach (var part in new[] { "Zahlungserinnerung", notice.Number, invoice.Number!, "Hotel Seeblick GmbH", "Elbchaussee 211", "1.190,00", "5,00", "23,80", "1.218,80", "25.06.2026" })
        {
            Assert.Contains(part, text, StringComparison.Ordinal);
        }

        await app.DunAsync(admin, async d => await d.SaveLevelsAsync([(await d.LevelsAsync()).Levels[0] with { Name = "Anders" }], (await d.LevelsAsync()).Revision));
        Assert.Equal(pdf.Sha256, (await app.DunAsync(admin, d => d.NoticePdfAsync(id)))!.Sha256);
        Assert.Equal("Zahlungserinnerung", (await app.DunAsync(admin, d => d.NoticeAsync(id)))!.LevelName);
    }

    [DatabaseFact]
    public async Task What_the_company_owes_is_taken_off_first_and_little_amounts_stay_out()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin);
        var old = await app.OverdueAsync(admin, contact, 30);                          // 238.00
        var newer = await app.OverdueAsync(admin, contact, 10, Line("Kabel", 1m, 50m)); // 59.50
        var paid = await app.InvoiceForAsync(admin, contact, null);
        await app.PayAsync(admin, paid.Id, 238m);
        await app.IssueAsync(admin, await app.CreditAsync(admin, paid, 1m));             // 119.00 owed to the contact
        await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 19m, ContactId = contact })); // and 19.00 without an invoice
        await app.DispatchAsync();

        var candidate = Assert.Single((await app.DunAsync(admin, d => d.ProposeAsync())).Contacts);
        Assert.Equal((159.50m, 138m), (candidate.Total, candidate.Credit));
        Assert.Equal([100m, 59.50m], candidate.Items.Select(i => i.Open));

        // too little to write for, also after the credit
        await app.SetPaymentsAsync(company, (PaymentsModule.MinimumKey, "60"));
        Assert.Equal([old.Number], Assert.Single((await app.DunAsync(admin, d => d.ProposeAsync())).Contacts).Items.Select(i => i.DocumentNumber));
        await app.SetPaymentsAsync(company, (PaymentsModule.MinimumKey, "100.01"));
        Assert.Empty((await app.DunAsync(admin, d => d.ProposeAsync())).Contacts);
        await app.SetPaymentsAsync(company, (PaymentsModule.MinimumKey, "0"));

        // the letter over the newer one alone: the credit still belongs to the oldest
        var item = (await app.ItemOfAsync(admin, newer.Id)).Item.Id;
        var notice = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])))).Notices);
        Assert.Equal(59.50m, notice.Total);

        // the credit is only named, never used up by a letter
        Assert.Equal(119m, (await app.ItemsAsync(admin, i => i.SummaryAsync(contact))).Sums[0].Credit);
        var other = (await app.ItemOfAsync(admin, old.Id)).Item.Id;
        var reduced = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([other])))).Notices);
        var text = TextOf((await app.DunAsync(admin, d => d.NoticePdfAsync(reduced.Id)))!.Content);
        Assert.Contains("238,00", text, StringComparison.Ordinal);
        Assert.Contains("138,00", text, StringComparison.Ordinal);
        Assert.Contains("100,00", text, StringComparison.Ordinal);
        Assert.Contains("Guthaben", text, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task What_is_paid_between_the_proposal_and_the_confirmation_is_left_out()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        var whole = await app.OverdueAsync(admin, contact, 30);
        var part = await app.OverdueAsync(admin, contact, 20);
        var proposal = Assert.Single((await app.DunAsync(admin, d => d.ProposeAsync())).Contacts);
        Assert.Equal(476m, proposal.Total);

        await app.PayAsync(admin, whole.Id, 238m);
        await app.PayAsync(admin, part.Id, 38m);
        var run = await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([.. proposal.Items.Select(i => i.ItemId)])));
        Assert.Equal(200m, Assert.Single(run.Notices).Total);
        Assert.Equal([whole.Number!], run.LeftOut);
        Assert.Equal([0, 1], await LevelsOfAsync(admin, whole.Id, part.Id));
    }

    [DatabaseFact]
    public async Task Confirmed_several_times_at_the_same_moment_it_writes_one_letter()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var contact = await app.CustomerAsync(admin);
        var one = await app.OverdueAsync(admin, contact, 30);
        var two = await app.OverdueAsync(admin, contact, 20);
        var items = (await app.DunAsync(admin, d => d.ProposeAsync())).Contacts[0].Items.Select(i => i.ItemId).ToList();
        var runs = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => app.DunAsync(admin, d => d.RunAsync(new DunningSelection(i % 2 == 0 ? items : [.. items.AsEnumerable().Reverse()])))));
        Assert.Equal(476m, Assert.Single(runs.SelectMany(r => r.Notices)).Total);
        Assert.Equal(5, runs.Count(r => r.LeftOut.Count == 2));
        Assert.Equal(1, (await NoticesAsync(admin)).Total);
        Assert.Equal([1, 1], await LevelsOfAsync(admin, one.Id, two.Id));
    }

    [DatabaseFact]
    public async Task A_payment_at_the_same_moment_comes_before_or_after_the_letter()
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        for (var round = 0; round < 4; round++)
        {
            var contact = await app.CustomerAsync(admin);
            var invoice = await app.OverdueAsync(admin, contact, 30);
            var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
            var run = app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])));
            var pay = app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = Today, Amount = 238m, Allocations = [new AllocationInput(item, 238m)] }));
            await Task.WhenAll(run, pay);

            // either the letter was first and asks for everything, or the money was and there is no letter
            var written = (await run).Notices;
            Assert.All(written, n => Assert.Equal(238m, n.Total));
            var after = await app.AgreeAsync(admin, invoice.Id);
            Assert.Equal((0m, written.Count, written.Count), (after.Open, after.Item.DunningLevel, after.Notices.Count));
        }
    }

    [DatabaseFact]
    public async Task The_next_letter_comes_after_the_days_of_its_level_and_none_after_the_last()
    {
        await using var own = new PaymentsFactory();
        var admin = TestActors.Admin(await own.CompanyAsync());
        var contact = await own.CustomerAsync(admin, c => c with { Language = "en" });
        var invoice = await own.OverdueAsync(admin, contact, 7);
        var item = (await own.ItemOfAsync(admin, invoice.Id)).Item.Id;
        var names = new List<string>();
        for (var level = 1; level <= 3; level++)
        {
            var notice = Assert.Single((await own.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])))).Notices);
            Assert.Equal(level, notice.Level);
            names.Add(notice.LevelName);

            // an English customer reads an English letter, its heading too
            var text = TextOf((await own.DunAsync(admin, d => d.NoticePdfAsync(notice.Id)))!.Content);
            Assert.Contains(level == 1 ? "Payment reminder" : "dunning letter", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Mahnung", text, StringComparison.Ordinal);

            own.Clock.Advance(TimeSpan.FromDays(13));
            Assert.Empty((await own.DunAsync(admin, d => d.ProposeAsync())).Contacts);
            own.Clock.Advance(TimeSpan.FromDays(1));
            Assert.Equal(level < 3 ? 1 : 0, (await own.DunAsync(admin, d => d.ProposeAsync())).Contacts.Count);
        }

        Assert.Equal(["Zahlungserinnerung", "1. Mahnung", "2. Mahnung"], names);
        own.Clock.Advance(TimeSpan.FromDays(60));
        Assert.Empty((await own.DunAsync(admin, d => d.ProposeAsync())).Contacts);

        // a younger invoice beside it: one letter over what is due, at the higher level of the two
        var next = await own.InvoiceForAsync(admin, contact, d => d with { DocumentDate = DateOnly.FromDateTime(own.Clock.GetUtcNow().UtcDateTime).AddDays(-30) });
        await own.DispatchAsync();
        Assert.Equal([next.Number], Assert.Single((await own.DunAsync(admin, d => d.ProposeAsync())).Contacts).Items.Select(i => i.DocumentNumber));
    }

    [DatabaseFact]
    public async Task The_levels_are_kept_as_a_whole_and_only_the_last_one_goes()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var stored = await app.DunAsync(admin, d => d.LevelsAsync());
        Assert.Equal([("Zahlungserinnerung", 7, 0m), ("1. Mahnung", 14, 0m), ("2. Mahnung", 14, 0m)], stored.Levels.Select(l => (l.Name, l.DaysAfter, l.Fee)));

        var changed = await app.DunAsync(admin, d => d.SaveLevelsAsync([.. stored.Levels, new DunningLevelDto(9, " Letzte Mahnung ", 10, 7.50m, true, 5, "payments.dunning.3", "Letzte Frist.")], stored.Revision));
        Assert.Equal((4, "Letzte Mahnung", 7.50m), (changed.Levels[^1].Level, changed.Levels[^1].Name, changed.Levels[^1].Fee));

        // somebody else was quicker
        Assert.Equal(BizConflictException.ConflictCode, await CodeAsync(() => app.DunAsync(admin, d => d.SaveLevelsAsync(stored.Levels, stored.Revision))));
        Assert.Equal(4, (await app.DunAsync(admin, d => d.LevelsAsync())).Levels.Count);

        var fewer = await app.DunAsync(admin, d => d.SaveLevelsAsync([.. changed.Levels.Take(2)], changed.Revision));
        Assert.Equal(2, fewer.Levels.Count);
        Assert.NotEqual(changed.Revision, fewer.Revision);
        fewer = await app.DunAsync(admin, d => d.SaveLevelsAsync([.. fewer.Levels, stored.Levels[2]], fewer.Revision));
        Assert.Equal(3, fewer.Levels.Count);

        async Task<string?> RefusedAsync(Func<DunningLevelDto, DunningLevelDto> change) =>
            await CodeAsync(() => app.DunAsync(admin, d => d.SaveLevelsAsync([change(fewer.Levels[0])], fewer.Revision)));
        Assert.Equal("required", await RefusedAsync(l => l with { Name = " " }));
        Assert.Equal("too_long", await RefusedAsync(l => l with { Name = new string('x', 61) }));
        Assert.Equal("invalid", await RefusedAsync(l => l with { DaysAfter = -1 }));
        Assert.Equal("invalid", await RefusedAsync(l => l with { PaymentDays = 366 }));
        Assert.Equal("invalid", await RefusedAsync(l => l with { Fee = 1.005m }));
        Assert.Equal("invalid", await RefusedAsync(l => l with { MailTemplate = "account.reset" }));
        Assert.Equal("invalid", await CodeAsync(() => app.DunAsync(admin, d => d.SaveLevelsAsync([], fewer.Revision))));

        // reading them needs no more than payments, changing them does
        var reader = TestActors.Person(company, PaymentsModule.Read, PaymentsModule.Dunning);
        Assert.Equal(3, (await app.DunAsync(reader, d => d.LevelsAsync())).Levels.Count);
        Assert.Equal("forbidden", await CodeAsync(() => app.DunAsync(reader, d => d.SaveLevelsAsync(fewer.Levels, fewer.Revision))));
    }

    [DatabaseFact]
    public async Task A_due_run_stands_in_the_list_of_what_to_do_until_it_is_done()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, c => c with { Name = "Zimtstern GmbH" });
        await app.OverdueAsync(admin, contact, 30);
        await app.OverdueAsync(admin, contact, 20);
        await app.DispatchAsync();
        await app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);

        var point = Assert.Single(await PointsAsync(admin));
        Assert.Equal(("Mahnlauf f\u00e4llig: 2 Rechnungen", "/payments/Dunning"), (point.Title, point.ActionHref));
        Assert.DoesNotContain("Zimtstern", point.Title + point.Line, StringComparison.Ordinal);
        Assert.Empty(await PointsAsync(TestActors.Person(company, PaymentsModule.Read)));

        var items = (await app.DunAsync(admin, d => d.ProposeAsync())).Contacts[0].Items.Select(i => i.ItemId).ToList();
        await app.DunAsync(admin, d => d.RunAsync(new DunningSelection(items)));
        await app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
        Assert.Empty(await PointsAsync(admin));

        async Task<List<TodoDto>> PointsAsync(BizActor actor) =>
            [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Where(t => t.Key == DunningTodoSource.Key)];
    }

    [DatabaseFact]
    public async Task Letters_show_only_with_the_rights_of_what_they_name()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var contact = await app.CustomerAsync(admin, c => c with { Name = "Zimtstern GmbH", InvoiceEmail = "geheim@zimtstern.example" });
        var invoice = await app.OverdueAsync(admin, contact, 30);
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
        var notice = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])))).Notices);
        await app.DispatchAsync();

        // payments only: nothing, and no trace in the search
        var bare = TestActors.Person(company, PaymentsModule.Read, PaymentsModule.Dunning);
        Assert.Equal("forbidden", await CodeAsync(() => app.DunAsync(bare, d => d.ProposeAsync())));
        Assert.Equal("forbidden", await CodeAsync(() => app.DunAsync(bare, d => d.RunAsync(new DunningSelection([item])))));
        Assert.Equal("forbidden", await CodeAsync(() => app.DunAsync(bare, d => d.NoticesAsync(ListRequest.Default))));
        Assert.Equal("forbidden", await CodeAsync(() => app.DunAsync(bare, d => d.NoticeAsync(notice.Id))));
        Assert.Empty(await FindAsync(bare, notice.Number));

        // with invoices, without contacts: numbers and amounts, no name, no address, no PDF
        var half = TestActors.Person(company, PaymentsModule.Read, PaymentsModule.Dunning, PaymentScope.ReadInvoices);
        var seen = (await app.DunAsync(half, d => d.NoticeAsync(notice.Id)))!;
        Assert.Equal((null, null, null, false, 238m), (seen.ContactName, seen.Email, seen.MailTo, seen.CanSend, seen.Total));
        Assert.Empty((await app.DunAsync(half, d => d.NoticesAsync(new ListRequest { Search = "Zimtstern" }))).Items);
        Assert.Null(Assert.Single((await app.DunAsync(half, d => d.NoticesAsync(new ListRequest { Search = notice.Number }))).Items).ContactName);
        Assert.Empty(await FindAsync(half, "Zimtstern"));
        Assert.DoesNotContain("Zimtstern", Assert.Single(await FindAsync(half, notice.Number)).Subtitle, StringComparison.Ordinal);
        Assert.Equal("forbidden", await CodeAsync(() => app.DunAsync(half, d => d.NoticePdfAsync(notice.Id))));
        Assert.Equal("forbidden", await CodeAsync(() => app.DunAsync(half, d => d.SendAsync(notice.Id, new DunningMailInput("a@b.example")))));
        using (var client = app.ClientAs(half))
        {
            Assert.DoesNotContain("Zimtstern", await client.AssertPageAsync("/payments/Dunning/Notices"), StringComparison.Ordinal);
            var page = await client.AssertPageAsync("/payments/Dunning/Notice?id=" + notice.Id);
            Assert.DoesNotContain("Zimtstern", page, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("data-notice-pdf", page, StringComparison.Ordinal);
        }

        // the history of the letter leaves out what it says of the contact
        async Task<HashSet<string>> FieldsAsync(BizActor actor) =>
            [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<Kernel.Audit.AuditTrail>().HistoryAsync(new RecordRef(PaymentsNames.NoticeRecord, notice.Id)))).Items.SelectMany(e => e.Changes).Select(c => c.Field)];
        var fields = await FieldsAsync(half);
        Assert.Contains("Number", fields);
        Assert.Empty(fields.Intersect(["ContactName", "ContactNumber", "Letter", "MailTo"]));

        // whoever only reads runs nothing
        var reader = TestActors.Person(company, PaymentsModule.Read, PaymentScope.ReadInvoices, PaymentScope.ReadContacts);
        Assert.Equal("Zimtstern GmbH", Assert.Single((await app.DunAsync(reader, d => d.NoticesAsync(new ListRequest { Search = "Zimtstern" }))).Items).ContactName);
        Assert.NotNull(await app.DunAsync(reader, d => d.NoticePdfAsync(notice.Id)));
        Assert.Equal("forbidden", await CodeAsync(() => app.DunAsync(reader, d => d.RunAsync(new DunningSelection([item])))));
        Assert.Equal("forbidden", await CodeAsync(() => app.DunAsync(reader, d => d.SendAsync(notice.Id, new DunningMailInput()))));

        // another company finds nothing of it
        var stranger = TestActors.Admin(await app.CompanyAsync());
        Assert.Null(await app.DunAsync(stranger, d => d.NoticeAsync(notice.Id)));
        Assert.Null(await app.DunAsync(stranger, d => d.NoticePdfAsync(notice.Id)));
        Assert.Equal("not_found", await CodeAsync(() => app.DunAsync(stranger, d => d.SendAsync(notice.Id, new DunningMailInput("a@b.example")))));
        Assert.Equal("item_not_found", await CodeAsync(() => app.DunAsync(stranger, d => d.RunAsync(new DunningSelection([item])))));
        Assert.Equal(0, (await NoticesAsync(stranger)).Total);
    }

    private static (int Level, string Name, decimal Open, decimal Fee, decimal Interest, decimal Total, DateOnly Until) Figures(DunningCandidateDto c) =>
        (c.Level, c.LevelName, c.Open, c.Fee, c.Interest, c.Total, c.PayUntil);

    private static string TextOf(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join(' ', document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text)).Replace('\u00a0', ' ');
    }

    private Task<DunningProposalDto> ProposeAsync(BizActor actor, DateOnly day) => app.DunAsync(actor, d => d.ProposeAsync(day));

    private Task<PageResult<DunningNoticeDto>> NoticesAsync(BizActor actor) => app.DunAsync(actor, d => d.NoticesAsync(ListRequest.Default));

    private async Task<List<int>> LevelsOfAsync(BizActor actor, params Guid[] invoices)
    {
        var levels = new List<int>();
        foreach (var invoice in invoices)
        {
            levels.Add((await app.ItemOfAsync(actor, invoice)).Item.DunningLevel);
        }

        return levels;
    }

    private Task<List<DunningEvent>> EventsAsync(long company) => app.AsAsync(TestActors.Admin(company), async sp =>
        (await sp.GetRequiredService<PaymentsDbContext>().OutboxMessage.AsNoTracking()
            .Where(m => m.CompanyId == company && m.Type == PaymentsEvents.DunningSent).OrderBy(m => m.Id).Select(m => m.Payload).ToListAsync())
        .Select(p => JsonSerializer.Deserialize<DunningEvent>(p, PageKit.Json)!).ToList());

    private async Task<List<RecordSummaryDto>> FindAsync(BizActor actor, string text) =>
        [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<Kernel.Records.ISearch>().SearchAsync(text))).Groups.SelectMany(g => g.Items).Where(i => i.Record.Type == PaymentsNames.NoticeRecord)];
}
