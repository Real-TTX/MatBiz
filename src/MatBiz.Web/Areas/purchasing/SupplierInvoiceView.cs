using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Purchasing;

/// <summary>What the pages of supplier invoices write the same way: titles, states, severities and the ways to their pages.</summary>
public static class SupplierInvoiceView
{
    /// <summary>The page of an invoice or a credit note.</summary>
    public static string Href(string typeId, Guid id) => SupplierInvoiceTypes.PagesOf(typeId) + "/Details?id=" + id.ToString("D");

    /// <summary>The page that says which line of an order a line is for.</summary>
    public static string MatchHref(Guid invoice, Guid? line = null) => SupplierInvoiceTypes.InvoicePages + "/Match?id=" + invoice.ToString("D") + (line is { } of ? "&line=" + of.ToString("D") : null);

    /// <summary>The page that books a payment to (or from) the supplier.</summary>
    public static string PayHref(Guid invoice) => "/purchasing/Pay?id=" + invoice.ToString("D");

    /// <summary>The page that puts a credit against an invoice.</summary>
    public static string OffsetHref(Guid credit) => "/purchasing/Offset?id=" + credit.ToString("D");

    /// <summary>The page that takes a booking back.</summary>
    public static string ReverseHref(Guid payment) => "/purchasing/ReversePayment?id=" + payment.ToString("D");

    /// <summary>The page that makes an invoice of what came of an order.</summary>
    public static string FromOrderHref(Guid order, Guid? receipt = null) =>
        SupplierInvoiceTypes.InvoicePages + "/FromOrder?order=" + order.ToString("D") + (receipt is { } of ? "&receipt=" + of.ToString("D") : null);

    /// <summary>What a paper is called: the number of the supplier, before one is known our own, else that it is a draft.</summary>
    public static string NumberOf(DocumentDto? document) =>
        document is null ? Text.T("doc.Editor.Draft") : TextOf(document, PurchasingDocuments.ExternalNumber) ?? document.Number ?? Text.T("doc.Editor.Draft");

    /// <summary>The kind and the number (<c>Eingangsrechnung RE-1</c>).</summary>
    public static string TitleOf(DocumentTypeDto type, DocumentDto? document)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.Name + " " + NumberOf(document);
    }

    /// <summary>A text field of the type; null for none.</summary>
    public static string? TextOf(DocumentDto document, string key)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.Fields.TryGetValue(key, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
    }

    /// <summary>Where a paper stands, as a person reads it, and its pill; one whose day is over says so first.</summary>
    public static (string Label, string Css) State(PurchaseInvoiceListItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Overdue
            ? (Text.T("purchasing.Payables.Status." + PayablesList.Overdue), DocumentFormat.Pill(DocumentTone.Danger))
            : State(item.TypeId, item.State);
    }

    /// <summary>The name of a state and its pill.</summary>
    public static (string Label, string Css) State(string typeId, string state)
    {
        var known = (typeId == PurchasingDocuments.CreditNote ? SupplierInvoiceTypes.CreditNote : SupplierInvoiceTypes.Invoice).States.FirstOrDefault(s => s.Key == state);
        return (known is null ? state : Text.T(known.LabelKey), DocumentFormat.Pill(known?.Tone ?? DocumentTone.Neutral));
    }

    /// <summary>How much a check matters, and its pill.</summary>
    public static (string Label, string Css) Severity(InvoiceCheckSeverity severity) => (Text.T("purchasing.Severity." + severity), DocumentFormat.Pill(severity switch
    {
        InvoiceCheckSeverity.Blocking => DocumentTone.Danger,
        InvoiceCheckSeverity.Deviation => DocumentTone.Warning,
        InvoiceCheckSeverity.Warning => DocumentTone.Info,
        _ => DocumentTone.Neutral,
    }));

    /// <summary>What a booking is; a reversal says what it takes back.</summary>
    public static string Kind(SupplierPaymentDto payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        var kind = Text.T("purchasing.PaymentKind." + payment.Kind);
        return payment.ReversesId is null ? kind : Text.T("purchasing.PaymentKind.ReversalOf", kind);
    }

    /// <summary>What a booking moved: money, else what was offset, else the cash discount.</summary>
    public static decimal Amount(SupplierPaymentDto payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return payment.Amount != 0m ? payment.Amount : payment.Offset != 0m ? payment.Offset : payment.CashDiscount;
    }
}
