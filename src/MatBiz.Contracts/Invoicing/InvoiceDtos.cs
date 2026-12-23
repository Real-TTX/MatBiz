using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using MatBiz.Contracts.Documents;

namespace MatBiz.Contracts.Invoicing;

/// <summary>
/// What is open of an issued invoice, now. <see cref="Open"/> = <see cref="Payable"/> + <see cref="Credited"/> − <see cref="Paid"/> −
/// <see cref="Settled"/>; negative when more was paid than is owed (a payment, then a credit note), which is shown and never hidden. "Overdue" is not
/// stored: <see cref="IsOverdue"/>.
/// </summary>
/// <param name="InvoiceId">The invoice.</param>
/// <param name="Currency">The currency of the amounts.</param>
/// <param name="DueDate">The day it is due.</param>
/// <param name="Payable">What the invoice asks for (gross and cash rounding).</param>
/// <param name="Credited">What its issued credit notes took back: negative or zero.</param>
/// <param name="Paid">The money received for it less the money given back.</param>
/// <param name="Settled">What was settled without money: cash discount, write-off, offset with something else than its own credit notes.</param>
/// <param name="Open">What is still open.</param>
/// <param name="PaidDate">The day nothing was open any more; null while something is.</param>
/// <param name="DunningLevel">The dunning level (V-10); zero for none.</param>
/// <param name="Sequence">The number of the last balance applied (<see cref="BalanceInput.Sequence"/>); zero for none.</param>
public sealed record InvoiceBalanceDto(
    Guid InvoiceId,
    string Currency,
    DateOnly? DueDate,
    decimal Payable,
    decimal Credited,
    decimal Paid,
    decimal Settled,
    decimal Open,
    DateOnly? PaidDate,
    int DunningLevel,
    long Sequence)
{
    /// <summary>Whether something is open and its day is over, seen from <paramref name="today"/> (the day of the company).</summary>
    public bool IsOverdue(DateOnly today) => Open > 0m && DueDate < today;
}

/// <summary>
/// What the payments know about an invoice (V-10): the state after a change, not the change. The credit notes of the same invoice are not in it: the
/// module invoicing counts them itself.
/// </summary>
/// <param name="Paid">The money received less the money given back.</param>
/// <param name="Sequence">A number that grows with every change of the invoice's open item; a balance that is not newer than the last one is ignored.</param>
/// <param name="PaidDate">The day of the last payment; null for the day of the company.</param>
/// <param name="DunningLevel">The dunning level.</param>
/// <param name="Settled">What was settled without money: cash discount, write-off, offset with something else than its own credit notes.</param>
public sealed record BalanceInput(decimal Paid, long Sequence, DateOnly? PaidDate = null, int DunningLevel = 0, decimal Settled = 0m);

/// <summary>An invoice or a credit note in the list, with what is open of it.</summary>
public sealed record InvoiceListItem : DocumentListItem
{
    /// <summary>For the JSON reader and an object initializer.</summary>
    [JsonConstructor]
    public InvoiceListItem()
    {
    }

    /// <summary>The row of the core with what the module adds.</summary>
    [SetsRequiredMembers]
    public InvoiceListItem(DocumentListItem item)
        : base(item)
    {
    }

    /// <summary>What is open: negative when more was paid than is owed; zero for a draft and a credit note.</summary>
    public decimal Open { get; init; }

    /// <summary>What was paid.</summary>
    public decimal Paid { get; init; }

    /// <summary>Something is open and the due day is over.</summary>
    public bool Overdue { get; init; }

    /// <summary>The dunning level (V-10); zero for none.</summary>
    public int DunningLevel { get; init; }

    /// <summary>The name of that level ("Zahlungserinnerung") while something is open; null for none.</summary>
    public string? DunningName { get; init; }
}

/// <summary>How many invoices are where, and what is open per currency: the counts of the views of the list, the tile and the badge of the menu.</summary>
/// <param name="All">Every invoice and credit note, drafts too.</param>
/// <param name="Open">The issued invoices something is open of.</param>
/// <param name="Overdue">Those of them whose day is over.</param>
/// <param name="Drafts">The drafts of invoices and credit notes.</param>
/// <param name="Paid">The invoices nothing is open of any more.</param>
/// <param name="Sums">The open amounts per currency, the one with the most invoices first.</param>
public sealed record InvoiceSummaryDto(int All, int Open, int Overdue, int Drafts, int Paid, IReadOnlyList<InvoiceSumDto> Sums);

/// <summary>What is open in one currency.</summary>
/// <param name="Currency">The currency.</param>
/// <param name="OpenCount">How many invoices.</param>
/// <param name="Open">What is open of them.</param>
/// <param name="OverdueCount">How many of them are overdue.</param>
/// <param name="Overdue">What is open of those.</param>
public sealed record InvoiceSumDto(string Currency, int OpenCount, decimal Open, int OverdueCount, decimal Overdue);
