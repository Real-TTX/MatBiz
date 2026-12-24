using MatBiz.Contracts;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages.Invoices;

/// <summary>
/// Which line of an order a line of an invoice (or credit note) is for (<c>/purchasing/Invoices/Match?id=&amp;line=</c>): one line at a time, chosen from what is
/// not billed yet, with "Speichern und n&#228;chste". "Neu vorschlagen" forgets what was chosen.
/// </summary>
[RequireRight(PurchasingRights.InvoicesWrite)]
public sealed class MatchModel(InvoiceMatchService matches, IDocuments documents, IBizHost host) : PurchasingPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The line; the first one without.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Line { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The line of the order; empty for none.</summary>
    [BindProperty]
    public string? OrderLine { get; set; }

    /// <summary>All lines of the invoice with what they are for.</summary>
    public InvoiceMatchDto Match { get; private set; } = null!;

    /// <summary>The line that is shown.</summary>
    public InvoiceLineMatchDto Current { get; private set; } = null!;

    /// <summary>Its place, from 1.</summary>
    public int Place { get; private set; }

    /// <summary>The line after it; null at the last one.</summary>
    public Guid? Next { get; private set; }

    /// <summary>What to choose from.</summary>
    public IReadOnlyList<Choice> Choices { get; private set; } = [];

    /// <summary>The kind and number of the document.</summary>
    public string DocumentTitle { get; private set; } = string.Empty;

    /// <summary>The currency of the prices.</summary>
    public string Currency { get; private set; } = string.Empty;

    /// <summary>The view of the document.</summary>
    public string BackHref { get; private set; } = string.Empty;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => ShowAsync(ct);

    /// <summary>Stores the choice and goes back to the document.</summary>
    public Task<IActionResult> OnPostAsync(CancellationToken ct) => SaveAsync(false, ct);

    /// <summary>Stores the choice and goes on to the next line.</summary>
    public Task<IActionResult> OnPostNextAsync(CancellationToken ct) => SaveAsync(true, ct);

    /// <summary>Proposes every line anew.</summary>
    public async Task<IActionResult> OnPostProposeAsync(CancellationToken ct)
    {
        if (await RunAsync(() => matches.ProposeAsync(Id, Revision, ct)) is { } refused)
        {
            return refused;
        }

        if (!ModelState.IsValid)
        {
            return await ShowAsync(ct);
        }

        Flash(Text.T("purchasing.Match.Proposed"));
        return Redirect(SupplierInvoiceView.MatchHref(Id, Line));
    }

    private async Task<IActionResult> SaveAsync(bool next, CancellationToken ct)
    {
        Guid? chosen = null;
        if (!string.IsNullOrEmpty(OrderLine))
        {
            if (Guid.TryParse(OrderLine, out var parsed))
            {
                chosen = parsed;
            }
            else
            {
                AddError(nameof(OrderLine), Text.T("purchasing.Error.OrderLineUnknown"));
            }
        }

        InvoiceMatchDto? saved = null;
        if (ModelState.IsValid && Line is { } line)
        {
            if (await RunAsync(async () => saved = await matches.SetAsync(Id, new InvoiceMatchInput([new InvoiceLineMatchInput(line, chosen)], Revision), ct)) is { } refused)
            {
                return refused;
            }
        }

        if (saved is null)
        {
            return await ShowAsync(ct);
        }

        var at = saved.Lines.ToList().FindIndex(l => l.LineId == Line);
        if (next && at >= 0 && at + 1 < saved.Lines.Count)
        {
            return Redirect(SupplierInvoiceView.MatchHref(Id, saved.Lines[at + 1].LineId));
        }

        Flash(Text.T("purchasing.Match.Saved"));
        return Redirect(SupplierInvoiceView.Href((await documents.GetAsync(Id, ct))!.TypeId, Id));
    }

    /// <summary>Runs a change; 403 and 404 come back as answers, everything else stands in the form.</summary>
    private async Task<IActionResult?> RunAsync(Func<Task> change)
    {
        try
        {
            await change();
            return null;
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code is "not_found" or "no_company" or "line_unknown")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            AddError(ex.Field == nameof(InvoiceLineMatchInput.OrderLineId) ? nameof(OrderLine) : null, Text.T(ex.TextKey, [.. ex.Args]));
            return null;
        }
    }

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (!Has(PurchasingRights.InvoicesRead))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (await matches.GetAsync(Id, ct) is not { } match || await documents.GetAsync(Id, ct) is not { } document)
        {
            return NotFound();
        }

        BackHref = SupplierInvoiceView.Href(document.TypeId, Id);
        var at = Line is null ? 0 : match.Lines.ToList().FindIndex(l => l.LineId == Line);
        if (!match.CanChange || match.Lines.Count == 0)
        {
            // approved in the meantime: there is nothing to choose any more
            return Redirect(BackHref);
        }

        if (at < 0)
        {
            return NotFound();
        }

        (Match, Current, Place) = (match, match.Lines[at], at + 1);
        Next = at + 1 < match.Lines.Count ? match.Lines[at + 1].LineId : null;
        Currency = document.Currency;
        var kind = (await documents.TypesAsync(ct)).First(t => t.Id == document.TypeId);
        DocumentTitle = SupplierInvoiceView.TitleOf(kind, document);
        OrderLine = ModelState.IsValid ? Current.OrderLineId?.ToString("D") : OrderLine;
        Choices =
        [
            new Choice(string.Empty, Text.T("purchasing.Match.None")),
            .. match.Candidates
                .OrderBy(c => c.OrderLineId != Current.OrderLineId)
                .ThenByDescending(c => c.ItemNumber is not null && c.ItemNumber == Current.ItemNumber)
                .Select(c => new Choice(c.OrderLineId.ToString("D"), LabelOf(c))),
        ];
        return Page();
    }

    private static string LabelOf(MatchCandidateDto line) => Text.T(
        "purchasing.Match.Candidate",
        line.OrderNumber ?? string.Empty,
        line.Position,
        line.Name,
        DocumentFormat.QuantityUnit(line.Received != 0m ? line.Received : line.Ordered, line.Unit, BizLanguages.Current),
        Text.T(line.Received != 0m ? "purchasing.Match.Received" : "purchasing.Match.Ordered"));
}
