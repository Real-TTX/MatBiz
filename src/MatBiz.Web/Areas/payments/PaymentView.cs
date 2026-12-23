using MatBiz.Contracts.Payments;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Payments;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Payments;

/// <summary>How the pages of the module write items and bookings, in the language of the page.</summary>
public static class PaymentView
{
    private static string Language => BizLanguages.Current;

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>What a booking is about: the money that came in or went out, or what of it is a dunning fee.</summary>
    public static decimal Amount(PaymentDto payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return payment.Amount + payment.Fee;
    }

    /// <summary>A day; a dash for none.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>Where an item stands, as a person reads it, and its pill: what is dunned or overdue goes before what is paid of it.</summary>
    public static (string Label, string Css) State(OpenItemDto item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item switch
        {
            { State: SettlementState.Credit } => (Text.T("payments.State.Credit"), DocumentFormat.Pill(DocumentTone.Info)),
            { State: SettlementState.Settled } => (Text.T("payments.State.Settled"), DocumentFormat.Pill(DocumentTone.Success)),
            { DunningName: { } name } => (name, DocumentFormat.Pill(DocumentTone.Danger)),
            { Overdue: true } => (Text.T("payments.State.Overdue"), DocumentFormat.Pill(DocumentTone.Danger)),
            { State: SettlementState.Partial } => (Text.T("payments.State.Partial"), DocumentFormat.Pill(DocumentTone.Warning)),
            _ => (Text.T("payments.State.Open"), DocumentFormat.Pill(DocumentTone.Neutral)),
        };
    }

    /// <summary>What a booking is; a reversal says what it takes back.</summary>
    public static string Kind(PaymentKind kind, bool reversal = false) =>
        reversal ? Text.T("payments.Kind.ReversalOf", Text.T("payments.Kind." + kind)) : Text.T("payments.Kind." + kind);

    /// <summary>What a booking did to an item.</summary>
    public static string Kind(AllocationKind kind) => Text.T("payments.AllocationKind." + kind);

    /// <summary>Where the mail of a letter stands, and its pill.</summary>
    public static (string Label, string Css) Mail(DunningMailState state) => (Text.T("payments.Mail." + state), DocumentFormat.Pill(state switch
    {
        DunningMailState.Sent => DocumentTone.Success,
        DunningMailState.Waiting => DocumentTone.Info,
        DunningMailState.Failed => DocumentTone.Danger,
        DunningMailState.Unclear => DocumentTone.Warning,
        _ => DocumentTone.Neutral,
    }));

    /// <summary>The page of an item: its document with everything booked on it.</summary>
    public static string Item(Guid document) => PaymentsModule.DocumentPage + "?id=" + document.ToString("D");

    /// <summary>The page of a dunning letter.</summary>
    public static string Notice(Guid id) => PaymentsModule.DunningPages + "/Notice?id=" + id.ToString("D");

    /// <summary>The page of a booking.</summary>
    public static string Payment(Guid id) => PaymentsModule.PaymentPages + "/Details?id=" + id.ToString("D");
}
