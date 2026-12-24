using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing.Business;
using MatBiz.Purchasing.Models;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Purchasing;

/// <summary>
/// The cash discount of an invoice and of the documents that take it back is one family (W-04): whatever the order of payment, parts, refunds, offsets and
/// reversals, the discount belongs to what is left of the invoice, per tax case and rate, and nothing is left of it when everything was taken back.
/// </summary>
[Collection(PurchasingCollection.Name)]
public sealed class DiscountFamilyTests(PurchasingFactory app)
{
    /// <summary>
    /// The steps: <c>P</c> pays the rest with the cash discount there is, <c>p</c> 50.00 without one; <c>1</c>, <c>2</c> and <c>3</c> take a part back;
    /// <c>R</c> refunds every credit less its discount, <c>r</c> 10.00 of the first; <c>O</c> offsets every credit with another invoice; <c>V</c> reverses the last
    /// booking that stands, <c>F</c> the first; <c>C</c> cancels what is left. Every walk ends with the cancellation and the refund of what is still open.
    /// </summary>
    private static readonly string[] Walks =
    [
        "P", "P1", "P1R", "P1R2R", "P12R", "P12CR", "P1C", "P1O2R", "P1O", "P1RV", "P1RVR2", "P1OV", "P1OVO2O", "P1F", "P1RF", "P1RFP", "P1RFP2R",
        "1P", "1P2", "1P2R", "1P2RV", "1P2O3", "12P3", "pP1R2", "p1P2R", "P1r2", "P1r2RVV", "P123", "P1R2R3", "P1CV", "P1CF", "PCRF", "P1RCRVF", "PV1P2R", "21PR3",
    ];

    [DatabaseFact]
    public Task Nothing_is_left_of_a_discount_with_one_rate() =>
        WalkAsync(new SupplierPaper { Lines = [new("Geraet", 4m, 33.33m), new("Kabel", 3m, 7.77m)] });

    [DatabaseFact]
    public Task Nothing_is_left_of_a_discount_with_two_rates() =>
        WalkAsync(new SupplierPaper { Lines = [new("Buch", 1m, 200.01m, Percent: 7m), new("Geraet", 3m, 333.33m)] });

    [DatabaseFact]
    public Task Nothing_is_left_of_a_discount_at_section_13b() => WalkAsync(new SupplierPaper
    {
        Lines = [new("Montage", 4m, 212.49m, Percent: 0m, Category: "AE"), new("Anfahrt", 3m, 17.17m, Percent: 0m, Category: "AE")], ExemptionReason = "Reverse charge",
    });

    private Task<T> PayablesAsync<T>(BizActor actor, Func<PayablesService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<PayablesService>()));

    private async Task WalkAsync(SupplierPaper paper)
    {
        var (company, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        for (var i = 0; i < Walks.Length; i++)
        {
            var invoice = await app.ApprovedAsync(admin, paper with { Number = "RE-" + i, Terms = "#SKONTO#TAGE=10#PROZENT=2.00#" });
            var target = Walks[i].Contains('O', StringComparison.Ordinal) ? await app.ApprovedAsync(admin, new SupplierPaper { Number = "Z-" + i, Lines = [new("Ziel", 1m, 9000m)] }) : null;
            var done = string.Empty;
            foreach (var step in Walks[i])
            {
                done += step;
                await StepAsync(admin, company.Id, invoice, target, step, done);
                await CheckAsync(company.Id, invoice.Id, Walks[i], done);
            }

            if (await app.StateAsync(admin, invoice.Id) != PurchaseInvoiceStates.Cancelled)
            {
                await StepAsync(admin, company.Id, invoice, target, 'C', done += "+C");
                await CheckAsync(company.Id, invoice.Id, Walks[i], done);
            }

            await StepAsync(admin, company.Id, invoice, target, 'R', done += "+R");
            if ((await FamilyAsync(company.Id, invoice.Id)).Rows[0].Open > 0m)
            {
                // its payment was reversed after the money came back: that is owed again
                await StepAsync(admin, company.Id, invoice, target, 'P', done += "+P");
            }

            var (rows, bookings) = await CheckAsync(company.Id, invoice.Id, Walks[i], done);
            Assert.True(rows.All(r => r.Open == 0m && r.Discount == 0m), $"{done}: open or discounted {Text(rows)}");
            Assert.True(rows.Sum(r => r.Paid + r.Offset) == 0m, $"{done}: money is left {Text(rows)}");
            Assert.True(bookings.Sum(b => b.CashDiscount) == 0m, $"{done}: a discount is left");
            Assert.True(CashDiscountRules.Sum(bookings.SelectMany(b => PurchaseParts.Read(b.DiscountTaxes))).Count == 0, $"{done}: a tax of a discount is left");
            foreach (var counter in rows.Where(r => r.CounterOfAppId is not null))
            {
                Assert.True(await app.StateAsync(admin, counter.DocumentAppId) == PurchaseInvoiceStates.Paid, $"{done}: a settled document is not paid");
            }
        }
    }

    private async Task StepAsync(BizActor admin, long company, DocumentDto invoice, DocumentDto? target, char step, string done)
    {
        try
        {
            switch (step)
            {
                case 'P' or 'p':
                    var balance = (await PayablesAsync(admin, p => p.GetAsync(invoice.Id)))!.Balance;
                    var discount = step == 'P' ? balance.CashDiscount : 0m;
                    await PayablesAsync(admin, p => p.PayAsync(invoice.Id, new SupplierPaymentInput { Amount = step == 'P' ? balance.Open - discount : 50m, CashDiscount = discount }));
                    break;
                case '1' or '2' or '3':
                    // the second line goes back with the first part, of the first line one piece at a time and the rest at last
                    var (first, second) = (invoice.Lines[0], invoice.Lines[1]);
                    CounterLineInput[] lines = (step, invoice.Lines.Count(l => l.Quantity == 1m)) switch
                    {
                        // two rates: the whole of one rate, then two of three pieces of the other one by one
                        ('1', 1) => [new(first.Id, 1m), new(second.Id, 1m)],
                        ('2', 1) or ('3', 1) => [new(second.Id, 1m)],
                        ('1', _) => [new(first.Id, 1m), new(second.Id, 2m)],
                        ('2', _) => [new(first.Id, 1m)],
                        _ => [new(first.Id, 2m), new(second.Id, 1m)],
                    };
                    var part = await app.DocsAsync(admin, d => d.CreateCounterAsync(invoice.Id, new CounterInput(lines)));
                    await app.InvoicesAsync(admin, i => i.ApproveAsync(part.Id));
                    break;
                case 'R' or 'O':
                    foreach (var credit in await CreditsAsync(admin, company, invoice.Id))
                    {
                        await (step == 'O'
                            ? PayablesAsync(admin, p => p.OffsetAsync(credit.InvoiceId, new SupplierOffsetInput(target!.Id)))
                            : PayablesAsync(admin, p => p.PayAsync(credit.InvoiceId, new SupplierPaymentInput { Amount = credit.CashDiscount - credit.Open, CashDiscount = -credit.CashDiscount })));
                    }

                    break;
                case 'r':
                    await PayablesAsync(admin, async p => await p.PayAsync((await CreditsAsync(admin, company, invoice.Id))[0].InvoiceId, new SupplierPaymentInput { Amount = 10m }));
                    break;
                case 'V' or 'F':
                    var standing = (await FamilyAsync(company, invoice.Id)).Bookings
                        .Where(b => b.ReversesId is null && b.Kind != SupplierPaymentKind.Cancellation).ToList();
                    var reversed = (await FamilyAsync(company, invoice.Id)).Bookings.Select(b => b.ReversesId).ToHashSet();
                    standing = [.. standing.Where(b => !reversed.Contains(b.Id))];
                    await PayablesAsync(admin, p => p.ReverseAsync((step == 'V' ? standing[^1] : standing[0]).AppId, new ReverseInput("falsch")));
                    break;
                default:
                    await app.InvoicesAsync(admin, i => i.CancelAsync(invoice.Id, "alles zurueck"));
                    break;
            }
        }
        catch (BizException e)
        {
            Assert.Fail($"{done}: {e.Code} {Text((await FamilyAsync(company, invoice.Id)).Rows)}");
        }
    }

    /// <summary>What the supplier owes for documents that take back <paramref name="invoice"/>.</summary>
    private async Task<List<PayableDto>> CreditsAsync(BizActor admin, long company, Guid invoice)
    {
        var credits = new List<PayableDto>();
        foreach (var row in (await FamilyAsync(company, invoice)).Rows.Where(r => r.Open < 0m))
        {
            credits.Add((await PayablesAsync(admin, p => p.GetAsync(row.DocumentAppId)))!.Balance);
        }

        return credits;
    }

    private Task<(List<SupplierInvoice> Rows, List<InvoicePayment> Bookings)> FamilyAsync(long company, Guid invoice) => app.DbAsync(company, async db =>
    {
        var rows = await db.SupplierInvoice.AsNoTracking().Where(i => i.DocumentAppId == invoice || i.CounterOfAppId == invoice).OrderBy(i => i.Id).ToListAsync();
        var ids = rows.Select(r => r.Id).ToList();
        return (rows, await db.InvoicePayment.AsNoTracking().Where(p => ids.Contains(p.SupplierInvoiceId)).OrderBy(p => p.Id).ToListAsync());
    });

    /// <summary>What holds after every step.</summary>
    private async Task<(List<SupplierInvoice> Rows, List<InvoicePayment> Bookings)> CheckAsync(long company, Guid invoice, string walk, string done)
    {
        var (rows, bookings) = await FamilyAsync(company, invoice);
        var family = Text(rows);
        Assert.True(rows.Sum(r => r.Credited) == 0m, $"{done}: what settles each other is not even {family}");
        foreach (var row in rows)
        {
            var own = bookings.Where(b => b.SupplierInvoiceId == row.Id).ToList();
            Assert.True(row.Payable == row.Credited + row.Paid + row.Discount + row.Offset + row.Open, $"{done}: a row does not add up {family}");
            Assert.True((row.Paid, row.Discount, row.Offset) == (own.Sum(b => b.Amount), own.Sum(b => b.CashDiscount), own.Sum(b => b.Offset)), $"{done}: the bookings say something else {family}");
        }

        foreach (var booking in bookings)
        {
            var parts = PurchaseParts.Read(booking.DiscountTaxes);
            Assert.True(parts.Sum(t => t.Gross) == booking.CashDiscount && parts.All(t => t.Net + t.Tax == t.Gross), $"{done}: the parts of a discount are not the discount");
        }

        // what stands of the invoice, and the discount of it
        var original = rows.Single(r => r.CounterOfAppId is null);
        var left = PurchaseParts.Read(original.Taxes);
        Assert.True(left.Sum(t => t.Gross) == rows.Sum(r => r.Payable) && rows.Sum(r => r.Payable) == original.Payable + original.TakenBack, $"{done}: what is left is wrong {family}");
        var taken = CashDiscountRules.Sum(bookings.SelectMany(b => PurchaseParts.Read(b.DiscountTaxes)));
        var settled = rows.All(r => r.Open == 0m) && original.Discount != 0m && !walk.Contains('p', StringComparison.Ordinal) && !walk.Contains('r', StringComparison.Ordinal);
        foreach (var part in left.Concat(taken).Select(t => (t.TaxCase, t.Percent)).Distinct())
        {
            var whole = left.Where(t => (t.TaxCase, t.Percent) == part).Sum(t => t.Gross);
            var discount = taken.Where(t => (t.TaxCase, t.Percent) == part).ToList();
            var (gross, tax) = (discount.Sum(t => t.Gross), discount.Sum(t => t.Tax));
            var rate = part.TaxCase == TaxCaseKeys.InputReverseCharge ? 0m : part.Percent; // the paper has no tax: nothing of the discount is one
            Assert.True(Math.Abs(tax - (gross * rate / (100m + rate))) <= 0.03m, $"{done}: {tax} is not the tax of {gross} at {part.Percent} % {family}");
            Assert.True(!settled || Math.Abs(gross - (whole * 0.02m)) <= 0.03m, $"{done}: {gross} is not 2 % of {whole} at {part.Percent} % {family}");
            Assert.True(rows.Any(r => r.Open != 0m) || (gross >= -0.02m && gross <= whole + 0.02m), $"{done}: a discount of {gross} on {whole} at {part.Percent} % {family}");
        }

        return (rows, bookings);
    }

    private static string Text(IEnumerable<SupplierInvoice> rows) =>
        string.Join(" | ", rows.Select(r => FormattableString.Invariant($"payable {r.Payable} credited {r.Credited} paid {r.Paid} discount {r.Discount} offset {r.Offset} open {r.Open}")));
}
