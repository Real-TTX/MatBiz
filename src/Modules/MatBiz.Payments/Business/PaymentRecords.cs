using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Payments.Business;

/// <summary>Bookings as a kind of record (K-13): found by their reference, with the right to read payments; the name of the contact only with the right for it.</summary>
internal sealed class PaymentSource(IBizHost host, PaymentService payments) : IRecordSource
{
    public string RecordType => PaymentsNames.PaymentRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await payments.GetAsync(id, ct) is { } payment ? Summary(payment) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await payments.SearchAsync(text, max, ct)).Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(PaymentsModule.Read);

    private RecordSummaryDto Summary(PaymentDto payment)
    {
        var language = host.Actor.Language;
        var parts = new[] { PaymentText.Day(payment.Date, language), payment.Reference, payment.ContactName }.Where(p => !string.IsNullOrWhiteSpace(p));
        var name = Text.In(language, payment.ReversesId is null ? "payments.Kind." + payment.Kind : "payments.Kind.Reversal");
        return new RecordSummaryDto(
            new RecordRef(RecordType, payment.Id),
            payment.Amount + payment.Fee is var money && money == 0m ? name : name + " " + PaymentText.Money(money, payment.Currency, language),
            string.Join(" \u00b7 ", parts),
            PaymentsModule.PaymentIcon);
    }
}

/// <summary>The names of the tabs the module adds.</summary>
public static class PaymentTabs
{
    /// <summary>The key of the tab "Zahlungen" at an invoice or a credit note.</summary>
    public const string Document = "payments.document";

    /// <summary>The key of the tab "Offene Posten" at a contact.</summary>
    public const string Contact = "payments.contact";

    /// <summary>The kind of record of the module contacts.</summary>
    public const string ContactType = "contacts.contact";
}

/// <summary>
/// The buttons at an invoice or a credit note: a payment while something is open, a refund while the company owes something (an invoice cancelled after it was
/// paid, a credit note on a paid one).
/// </summary>
internal abstract class DocumentPaymentActions(IBizHost host, OpenItemService items, ItemLedger ledger, PaymentScope scope, string recordType) : IRecordActions
{
    public string RecordType => recordType;

    public async Task<IReadOnlyList<RecordActionDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!items.MayRead || !host.Actor.Has(PaymentsModule.Record) || await ledger.OfDocumentAsync(record.Id, ct) is not { } item)
        {
            return [];
        }

        var invoice = item.InvoiceAppId;
        var family = await scope.Db.OpenItem.AsNoTracking().Where(i => i.DocumentAppId == invoice || i.CounterOfAppId == invoice).OrderBy(i => i.Id).ToListAsync(ct);
        string T(string key) => Text.In(host.Actor.Language, key);
        if (family.FirstOrDefault(i => i.Open < 0m) is { } credit)
        {
            return [new RecordActionDto("payments.refund", T("payments.Action.Refund"), PaymentsModule.PaymentIcon, PaymentsModule.PaymentPages + "/Refund?item=" + credit.AppId.ToString("D"))];
        }

        return item.Open > 0m
            ? [new RecordActionDto("payments.record", T("payments.Action.Record"), PaymentsModule.PaymentIcon, PaymentsModule.PaymentPages + "/New?item=" + item.AppId.ToString("D"))]
            : [];
    }
}

/// <summary>The buttons at an invoice.</summary>
internal sealed class InvoicePaymentActions(IBizHost host, OpenItemService items, ItemLedger ledger, PaymentScope scope)
    : DocumentPaymentActions(host, items, ledger, scope, InvoicingDocuments.Invoice);

/// <summary>The buttons at a credit note.</summary>
internal sealed class CreditNotePaymentActions(IBizHost host, OpenItemService items, ItemLedger ledger, PaymentScope scope)
    : DocumentPaymentActions(host, items, ledger, scope, InvoicingDocuments.CreditNote);

/// <summary>The tab "Zahlungen" at an issued invoice or credit note, with the number of its bookings.</summary>
internal abstract class DocumentPaymentsTab(IBizHost host, OpenItemService items, string recordType) : IRecordTabs
{
    public string RecordType => recordType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!items.MayRead || await items.ForDocumentAsync(record.Id, ct) is not { } detail)
        {
            return [];
        }

        var count = detail.Bookings.Select(b => b.PaymentId).Distinct().Count();
        return
        [
            new RecordTabDto(
                PaymentTabs.Document, Text.In(host.Actor.Language, "payments.Tab.Document"), PaymentsModule.PaymentIcon, PaymentsModule.DocumentPage + "?id=" + record.Id.ToString("D"), count == 0 ? null : count),
        ];
    }
}

/// <summary>The tab at an invoice.</summary>
internal sealed class InvoicePaymentsTab(IBizHost host, OpenItemService items) : DocumentPaymentsTab(host, items, InvoicingDocuments.Invoice);

/// <summary>The tab at a credit note.</summary>
internal sealed class CreditNotePaymentsTab(IBizHost host, OpenItemService items) : DocumentPaymentsTab(host, items, InvoicingDocuments.CreditNote);

/// <summary>The tab "Offene Posten" at a contact, with their number.</summary>
internal sealed class ContactItemsTab(IBizHost host, OpenItemService items) : IRecordTabs
{
    public string RecordType => PaymentTabs.ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!items.MayRead)
        {
            return [];
        }

        var count = (await items.SummaryAsync(record.Id, ct)).Open;
        return [new RecordTabDto(PaymentTabs.Contact, Text.In(host.Actor.Language, "payments.Tab.Contact"), "list-checks", PaymentsModule.ContactPage + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}
