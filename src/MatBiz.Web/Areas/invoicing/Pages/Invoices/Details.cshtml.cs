using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Invoicing.Pages.Invoices;

/// <summary>
/// The view of an invoice (<c>/invoicing/Invoices/Details?id=</c>): what is open of it, its paper, its chain, "Rechnung stornieren" (an action of its
/// type) and "Gutschrift", which starts a credit note over everything still open; what stays on the invoice is taken out of it there.
/// </summary>
[RequireRight(InvoicingModule.Read)]
public sealed class DetailsModel(IServiceProvider services) : DocumentViewPage(services)
{
    protected override string TypeId => InvoicingDocuments.Invoice;

    protected override string Icon => InvoicingModule.InvoiceIcon;

    protected override bool ShowsPaper => true;

    /// <summary>Whether "Gutschrift" is offered: the invoice stands and the person may issue and write.</summary>
    public bool CanCredit => View.Document.Phase == DocumentPhase.Issued && MayCredit;

    private bool MayCredit => Actor.Has(InvoicingModule.Issue) && Actor.Has(InvoicingModule.Write);

    /// <summary>Starts the credit note: a draft with everything that is still open of the invoice, opened in its editor; or the draft that has it already.</summary>
    public async Task<IActionResult> OnPostCreditAsync(CancellationToken ct)
    {
        if (!MayCredit)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            if (await TypeAsync(ct) is null)
            {
                return RefuseType();
            }

            if (await Documents.GetAsync(Id, ct) is not { } document || document.TypeId != TypeId)
            {
                return NotFound();
            }

            var open = (await Documents.OpenQuantitiesAsync(Id, InvoicingDocuments.CreditNote, ct)).Where(l => l.Open != 0m).ToList();
            if (open.Count == 0)
            {
                // a draft holds what is left (the newest when there are several): that is the one meant
                if ((await Documents.ChainAsync(Id, ct)).Counters.LastOrDefault(c => c.Phase == DocumentPhase.Draft) is { } waiting)
                {
                    return Redirect(InvoicingModule.CreditNotePages + "/Edit?id=" + waiting.Id);
                }

                AddError(null, T("invoicing.Error.NothingToCredit"));
                return await ShowAgainAsync(ct);
            }

            var credit = await Documents.CreateCounterAsync(Id, new CounterInput([.. open.Select(l => new CounterLineInput(l.LineId, l.Open))]), ct);
            return Redirect(InvoicingModule.CreditNotePages + "/Edit?id=" + credit.Id);
        }
        catch (BizException ex) when (Refusal(ex) is { } refused)
        {
            return refused;
        }
        catch (BizException ex)
        {
            AddError(null, T(ex.TextKey, [.. ex.Args]));
            return await ShowAgainAsync(ct);
        }
    }

    protected override Task<DocumentPanel?> PanelAsync(DocumentDto document, CancellationToken ct) => InvoicePanel.LoadAsync(HttpContext.RequestServices, document, Language, ct);
}
