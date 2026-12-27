using System.Net;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Payments.Data;
using MatBiz.Tests.Client;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Payments;

/// <summary>What of a payment is the fee or the interest of a dunning letter: a booking of its own that enters no open item and is no credit of the customer.</summary>
[Collection(PaymentsCollection.Name)]
public sealed class PaymentFeeTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task A_paid_fee_is_no_credit_on_the_next_letter()
    {
        var (admin, contact, notice, payment) = await PaidAsync();
        Assert.Equal(5m, payment.Unallocated);
        var proposal = (await app.PayAsync(admin, p => p.ProposeFeeAsync(payment.Id)))!;
        Assert.Equal((5m, notice.Id, notice.Number), (proposal.Amount, proposal.NoticeId, proposal.NoticeNumber));

        var fee = await app.PayAsync(admin, p => p.BookFeeAsync(payment.Id, new FeeInput(NoticeId: notice.Id)));
        Assert.Equal((PaymentKind.Fee, 0m, 5m, payment.Id, notice.Id), (fee.Kind, fee.Amount, fee.Fee, fee.OriginId, fee.NoticeId));
        Assert.Empty(fee.Allocations);
        Assert.Equal(0m, (await RestAsync(admin, payment.Id)));
        Assert.Null(await app.PayAsync(admin, p => p.ProposeFeeAsync(payment.Id)));

        // the next letter asks for its invoice and its own fee, and takes nothing off
        var second = await app.OverdueAsync(admin, contact, 30, Line("Anlage", 1m, 200m)); // 238.00
        var candidate = Assert.Single((await app.DunAsync(admin, d => d.ProposeAsync())).Contacts);
        Assert.Equal((238m, 0m, 5m, 243m), (candidate.Open, candidate.Credit, candidate.Fee, candidate.Total));
        Assert.Equal(238m, (await app.AgreeAsync(admin, second.Id)).Open);
        Assert.Equal(0m, (await app.AgreeAsync(admin, notice.Items[0].DocumentAppId)).Open);
    }

    [DatabaseFact]
    public async Task A_fee_is_taken_back_alone_or_with_its_payment()
    {
        var (admin, _, notice, payment) = await PaidAsync();
        var invoice = notice.Items[0].DocumentAppId;
        async Task<PaymentDto> BookAsync() => await app.PayAsync(admin, p => p.BookFeeAsync(payment.Id, new FeeInput(5m, notice.Id)));
        var first = await BookAsync();
        var back = await app.PayAsync(admin, p => p.ReverseAsync(first.Id, new ReverseInput("Kulanz")));
        Assert.Equal((PaymentKind.Fee, -5m, first.Id, payment.Id), (back.Kind, back.Fee, back.ReversesId, back.OriginId));
        Assert.Equal(5m, await RestAsync(admin, payment.Id));
        Assert.Equal("already_reversed", await CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(first.Id, new ReverseInput("noch einmal")))));
        Assert.NotNull(await app.PayAsync(admin, p => p.ProposeFeeAsync(payment.Id))); // taken back: it is asked for again

        // with its payment: both have a reversal of their own, and nothing is left anywhere
        var second = await BookAsync();
        var gone = await app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Geplatzt")));
        Assert.Equal((-1195m, 0m), (gone.Amount, gone.Fee));
        var fee = (await app.PayAsync(admin, p => p.GetAsync(second.Id)))!;
        Assert.NotNull(fee.ReversedById);
        Assert.False(fee.CanReverse);
        Assert.Equal("already_reversed", await CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(second.Id, new ReverseInput("x")))));
        Assert.Equal((1190m, 0m), ((await app.AgreeAsync(admin, invoice)).Open, await RestAsync(admin, payment.Id)));

        // for accounting and exports: lines of their own without an invoice and a tax, and what belongs to nobody adds up to nothing
        var lines = await app.AsAsync(admin, sp => sp.GetRequiredService<IReceivablesReader>().PaymentsAsync(PaymentsFactory.Today, PaymentsFactory.Today));
        var fees = lines.Where(l => l.Kind == PaymentKind.Fee).ToList();
        Assert.Equal([5m, -5m, 5m, -5m], fees.Select(l => l.Fee));
        Assert.All(fees, l => Assert.Equal((0m, payment.Id, notice.Id, 0), (l.Amount, l.OriginId, l.NoticeId, l.Allocations.Count)));
        Assert.All(lines.Where(l => l.Kind != PaymentKind.Fee), l => Assert.Equal(0m, l.Fee));
        Assert.Equal(0m, lines.Sum(l => l.Amount - l.Fee - l.Allocations.Where(a => a.Kind == AllocationKind.Payment).Sum(a => a.Amount)));

        // and each has its event
        var events = await app.AsAsync(admin, sp => sp.GetRequiredService<PaymentsDbContext>().OutboxMessage.AsNoTracking()
            .Where(m => m.CompanyId == admin.CompanyId && (m.Type == PaymentsEvents.PaymentRecorded || m.Type == PaymentsEvents.PaymentReversed)).OrderBy(m => m.Id).Select(m => new { m.Type, m.Payload }).ToListAsync());
        Assert.Equal(
            [(PaymentsEvents.PaymentRecorded, 5m), (PaymentsEvents.PaymentReversed, -5m), (PaymentsEvents.PaymentRecorded, 5m), (PaymentsEvents.PaymentReversed, -5m)],
            events.Select(e => (e.Type, System.Text.Json.JsonSerializer.Deserialize<ReceivedPaymentDto>(e.Payload, PageKit.Json)!.Fee)).Where(e => e.Fee != 0m));
    }

    [DatabaseFact]
    public async Task A_fee_never_takes_more_than_is_left_and_needs_the_rights_of_a_payment()
    {
        var (admin, contact, notice, payment) = await PaidAsync();
        Task<PaymentDto> BookAsync(BizActor actor, FeeInput input) => app.PayAsync(actor, p => p.BookFeeAsync(payment.Id, input));
        Assert.Equal("exceeds_payment", await CodeAsync(() => BookAsync(admin, new FeeInput(5.01m))));
        Assert.Equal("invalid_amount", await CodeAsync(() => BookAsync(admin, new FeeInput(0m))));
        Assert.Equal("invalid_amount", await CodeAsync(() => BookAsync(admin, new FeeInput(1.005m))));
        Assert.Equal("date_future", await CodeAsync(() => BookAsync(admin, new FeeInput(5m, Date: PaymentsFactory.Today.AddDays(1)))));
        Assert.Equal("notice_not_found", await CodeAsync(() => BookAsync(admin, new FeeInput(5m, Guid.NewGuid()))));

        // the letter of somebody else is none of this payment
        var other = await app.OverdueAsync(admin, await app.CustomerAsync(admin), 30);
        var foreign = Assert.Single((await app.DunAsync(admin, async d => await d.RunAsync(new DunningSelection([(await app.ItemOfAsync(admin, other.Id)).Item.Id])))).Notices).Id;
        Assert.Equal("notice_not_found", await CodeAsync(() => BookAsync(admin, new FeeInput(5m, foreign))));

        var company = admin.CompanyId!.Value;
        Assert.Equal("forbidden", await CodeAsync(() => BookAsync(TestActors.Person(company, PaymentsModule.Read, PaymentsModule.Manage, PaymentScope.ReadInvoices), new FeeInput(5m))));
        var till = TestActors.Person(company, PaymentsModule.Read, PaymentsModule.Record);
        Assert.Equal("forbidden", await CodeAsync(() => BookAsync(till, new FeeInput(5m, notice.Id))));
        Assert.Null(await app.PayAsync(till, p => p.ProposeFeeAsync(payment.Id)));
        var part = await BookAsync(till, new FeeInput(2m));
        Assert.Equal((2m, null, null), (part.Fee, part.NoticeId, part.NoticeNumber));

        // another company does not find the payment
        var stranger = TestActors.Admin(await app.CompanyAsync());
        Assert.Equal("not_found", await CodeAsync(() => app.PayAsync(stranger, p => p.BookFeeAsync(payment.Id, new FeeInput()))));

        // five at the same moment take what is left once
        var codes = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => CodeAsync(() => BookAsync(admin, new FeeInput(3m)))));
        Assert.Equal((1, 4), (codes.Count(c => c is null), codes.Count(c => c == "nothing_left")));
        Assert.Equal(0m, await RestAsync(admin, payment.Id));
        Assert.Equal(contact, payment.ContactAppId);

        // a rest that was partly given back or booked keeps its payment safe from being taken back twice
        var codesBack = await Task.WhenAll(
            CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Falsch")))),
            CodeAsync(() => app.PayAsync(admin, p => p.ReverseAsync(part.Id, new ReverseInput("Falsch")))));
        Assert.Null(codesBack[0]);
        Assert.True(codesBack[1] is null or "already_reversed", codesBack[1]);
        Assert.Equal(0m, await RestAsync(admin, payment.Id));
    }

    [DatabaseFact]
    public async Task The_page_proposes_exactly_the_fee_of_the_letter()
    {
        var (admin, _, notice, payment) = await PaidAsync();
        using var client = app.ClientAs(admin);
        var details = "/payments/Payments/Details?id=" + payment.Id;
        Assert.Matches("mat-btn--primary\"[^>]*data-payment-fee=\"notice\"", await client.AssertPageAsync(details));
        var address = "/payments/Payments/Fee?id=" + payment.Id;
        var page = await client.AssertPageAsync(address, "Als Mahngeb\u00fchr buchen");
        Assert.Contains(notice.Number, page, StringComparison.Ordinal);
        Assert.Contains("value=\"5,00\"", page, StringComparison.Ordinal);
        var key = Guid.CreateVersion7();
        var fields = new Dictionary<string, string> { ["Id"] = payment.Id.ToString(), ["Key"] = key.ToString(), ["Notice"] = notice.Id.ToString(), ["Amount"] = "5,00", ["Date"] = "2026-06-15" };
        fields["__RequestVerificationToken"] = await client.TokenAsync(address); // one form, clicked twice
        foreach (var said in new[] { "Mahngeb\u00fchr gebucht", "Das ist schon gebucht." })
        {
            using var content = new FormUrlEncodedContent(fields);
            using var booked = await client.PostAsync(new Uri("/payments/Payments/Fee", UriKind.Relative), content);
            Assert.Equal(HttpStatusCode.Redirect, booked.StatusCode);
            page = await client.AssertPageAsync(details);
            Assert.Contains(said, page, StringComparison.Ordinal);
            Assert.DoesNotContain("data-payment-fee", page, StringComparison.Ordinal);
        }

        // the booking names the letter, and the list knows its kind
        page = await client.AssertPageAsync("/payments/Payments/Details?id=" + key, "Mahngeb\u00fchr");
        Assert.Contains("/payments/Dunning/Notice?id=" + notice.Id, page, StringComparison.Ordinal);
        Assert.Contains("5,00", await client.AssertPageAsync("/payments/Payments?kind=Fee"), StringComparison.Ordinal);

        // a rest that is something else: the person says how much
        var plain = await app.PayAsync(admin, p => p.RecordAsync(new PaymentInput { Date = PaymentsFactory.Today, Amount = 7m, ContactId = payment.ContactAppId }));
        Assert.Matches("mat-btn--secondary\"[^>]*data-payment-fee", await client.AssertPageAsync("/payments/Payments/Details?id=" + plain.Id));
        Assert.DoesNotContain("value=\"7,00\"", await client.AssertPageAsync("/payments/Payments/Fee?id=" + plain.Id), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_client_books_a_fee_over_the_api_once()
    {
        var (admin, _, notice, payment) = await PaidAsync();
        using var client = app.ClientAs(admin);
        var input = new FeeInput(NoticeId: notice.Id, Id: Guid.CreateVersion7());
        var address = $"/api/apps/v1/payments/payments/{payment.Id}/fee";
        using (var first = await client.PostJsonAsync(address, input))
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }

        using var again = await client.PostJsonAsync(address, input);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        using var none = await client.PostJsonAsync(address, new FeeInput());
        await none.ProblemAsync(HttpStatusCode.UnprocessableEntity, "nothing_left");
    }

    [DatabaseFact]
    public async Task A_fee_the_bank_booked_long_ago_is_still_proposed()
    {
        // the bank line of a closed month, assigned eighty days later: booked today, paid then
        var (admin, _, notice, payment) = await PaidAsync(PaymentsFactory.Today.AddDays(-80));
        Assert.Equal((PaymentsFactory.Today, (DateOnly?)PaymentsFactory.Today.AddDays(-80)), (payment.Date, payment.PaidOn));
        Assert.Equal(notice.Id, (await app.PayAsync(admin, p => p.ProposeFeeAsync(payment.Id)))?.NoticeId);
    }

    /// <summary>An invoice over 1,190.00 whose letter asked for a fee of 5.00, and a payment of 1,195.00 for it.</summary>
    private async Task<(BizActor Admin, Guid Contact, DunningNoticeDetailDto Notice, PaymentDto Payment)> PaidAsync(DateOnly? paidOn = null)
    {
        var admin = TestActors.Admin(await app.CompanyAsync());
        var levels = await app.DunAsync(admin, d => d.LevelsAsync());
        await app.DunAsync(admin, d => d.SaveLevelsAsync([.. levels.Levels.Select(l => l with { Fee = 5m })], levels.Revision));
        var contact = await app.CustomerAsync(admin);
        var invoice = await app.OverdueAsync(admin, contact, paidOn is null ? 30 : 120, Line("Anlage", 1m, 1000m));
        var item = (await app.ItemOfAsync(admin, invoice.Id)).Item.Id;
        var notice = Assert.Single((await app.DunAsync(admin, d => d.RunAsync(new DunningSelection([item])))).Notices).Id;
        var payment = await app.PayAsync(admin, p => p.RecordAsync(
            new PaymentInput { Date = PaymentsFactory.Today, PaidOn = paidOn, Amount = 1195m, Allocations = [new AllocationInput(item, 1190m)] }, paidOn is null ? null : "test", paidOn is null ? null : contact.ToString(), default));
        return (admin, contact, (await app.DunAsync(admin, d => d.NoticeAsync(notice)))!, payment);
    }

    private async Task<decimal> RestAsync(BizActor admin, Guid payment) => (await app.PayAsync(admin, p => p.GetAsync(payment)))!.Unallocated;
}
