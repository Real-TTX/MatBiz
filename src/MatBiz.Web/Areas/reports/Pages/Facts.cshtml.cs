using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Reports;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Reports;
using MatBiz.Reports.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Reports.Pages;

/// <summary>
/// The single values (<c>/reports/Facts</c>): what the figures are made of, the newest first, each with the way to its document. "Neu einlesen" reads every document again.
/// </summary>
[RequireRight(ReportsModule.Read)]
public sealed class FactsModel(ReportService reports, SavedViewService views, IRecordLinks records, ITransfers transfers, IBizHost host) : UiPageModel
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<FactDto> List { get; private set; } = null!;

    /// <summary>The names of the tax cases of the rows.</summary>
    public IReadOnlyDictionary<string, string> TaxCases { get; private set; } = new Dictionary<string, string>();

    /// <summary>Whether older documents are still being read.</summary>
    public bool Reading { get; private set; }

    /// <summary>Whether the person may have everything read again.</summary>
    public bool MayRebuild => host.Actor.Has(ReportsModule.Manage);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return Redirect("/");
        }

        var definition = await reports.FactsDefinitionAsync(null, ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = await reports.FactsDefinitionAsync(state.Request.Filters, ct);

        // a filter that takes any value but names none has nothing to offer in the dialog
        definition = definition with { Filters = [.. definition.Filters.Where(f => !f.AnyValue || f.Options.Count > 0)] };
        var page = await reports.FactsAsync(state.Request, ct);
        List = ListViews.Page(definition, state, page, ReportsModule.FactPages, await ListExport.HrefAsync(transfers, FactList.Id, state.Request, ct));
        var cases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in page.Items.Select(f => f.TaxCase).OfType<string>().Distinct())
        {
            cases[key] = await reports.TaxCaseNameAsync(key, null, ct);
        }

        TaxCases = cases;
        Reading = await reports.ReadingAsync(ct);
        return Page();
    }

    /// <summary>Reads every document again.</summary>
    public async Task<IActionResult> OnPostRebuildAsync(CancellationToken ct)
    {
        try
        {
            var done = await reports.RebuildAsync(ct);
            Flash(done.Changed == 0 ? Text.T("reports.Rebuild.Same", done.Documents) : Text.T("reports.Rebuild.Changed", done.Documents, done.Changed));
        }
        catch (BizException ex) when (ex.Code == BizActor.ForbiddenCode)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect(ReportsModule.FactPages);
    }

    /// <summary>The page of the document of <paramref name="fact"/>; null while its module is off.</summary>
    public string? Document(FactDto fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        return records.HrefOf(new RecordRef(fact.DocumentType, fact.DocumentId));
    }

    /// <summary>What the value came from, when it has no number.</summary>
    public string Name(FactDto fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        return fact.Reference ?? records.TypeOf(fact.DocumentType)?.Label ?? Text.T("reports.Kind." + fact.Kind);
    }
}
