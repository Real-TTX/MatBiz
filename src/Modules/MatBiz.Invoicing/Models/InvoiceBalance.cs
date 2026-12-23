using MatBiz.Kernel.Data;

namespace MatBiz.Invoicing.Models;

/// <summary>
/// What is open of an issued invoice (table <c>invoicing.InvoiceBalance</c>), one row per invoice, written in the transaction of the document: at the
/// issue, with every credit note, with every balance of the payments. Worked out from documents and payments, so no audit log of its own; the change
/// log names the invoice, whose revision goes up with it.
/// </summary>
internal sealed class InvoiceBalance : CompanyEntity, INotAudited, INotInChangeLog
{
    /// <summary>The invoice (the document's AppId).</summary>
    public Guid InvoiceAppId { get; set; }

    public string Currency { get; set; } = string.Empty;

    /// <summary>The due date of the invoice; fixed with it.</summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>What the invoice asks for: gross and cash rounding.</summary>
    public decimal Payable { get; set; }

    /// <summary>What its issued credit notes took back: negative or zero.</summary>
    public decimal Credited { get; set; }

    /// <summary>The money received less the money given back.</summary>
    public decimal PaidAmount { get; set; }

    /// <summary>What was settled without money.</summary>
    public decimal Settled { get; set; }

    /// <summary><see cref="Payable"/> + <see cref="Credited"/> − <see cref="PaidAmount"/> − <see cref="Settled"/>; negative when overpaid.</summary>
    public decimal OpenAmount { get; set; }

    /// <summary>The day nothing was open any more; null while something is.</summary>
    public DateOnly? PaidDate { get; set; }

    public int DunningLevel { get; set; }

    /// <summary>The number of the last balance of the payments; an older one never overwrites it.</summary>
    public long Sequence { get; set; }

    /// <summary>Works out <see cref="OpenAmount"/> and <see cref="PaidDate"/> after a change on <paramref name="day"/>.</summary>
    public void Settle(DateOnly day)
    {
        OpenAmount = Payable + Credited - PaidAmount - Settled;
        PaidDate = OpenAmount > 0m ? null : PaidDate ?? day;
    }
}
