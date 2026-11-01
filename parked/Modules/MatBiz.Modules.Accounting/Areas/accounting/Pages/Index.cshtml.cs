using MatBiz.Modules.Accounting.Data;
using MatBiz.Modules.Accounting.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Accounting.Pages;

/// <summary>The journal: every entry, newest first, with its amount and its document.</summary>
[RequirePermission(AccountingModule.Permissions.Read)]
public sealed class IndexModel(AccountingService accounting, IPlatformContext platform, IRecordLinks links, IEventReplay replay) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanBook => platform.Has(AccountingModule.Permissions.Book);

    public bool IsEmpty { get; private set; }

    public async Task OnGetAsync()
    {
        Head("Journal", platform.TenantName, ("Finanzen", null), ("Journal", null));
        await accounting.EnsureChartAsync(HttpContext.RequestAborted);
        var result = await ListBuilder.RunAsync(accounting.Entries().Include(e => e.Lines), Request, Spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        IsEmpty = result.Toolbar.Total == 0;
        Table = TableModel.Of("journal-table", "Journal", result.Items,
        [
            (new TableColumn("Nr.", Numeric: true), e => Ui.Link(e.Number.ToString(Fmt.Culture), $"/accounting/Entry?id={e.Id}")),
            (new TableColumn("Datum"), e => Ui.Text(Fmt.Date(e.EntryDate))),
            (new TableColumn("Buchungstext"), e => Ui.NameWithSub(e.Text, null, e.IsReversed ? "storniert" : e.ReversesId is not null ? "Storno" : null)),
            (new TableColumn("Betrag", Numeric: true), e => Ui.Text(Fmt.Money(e.Lines.Sum(l => l.Debit)))),
            (new TableColumn("Beleg", HideOnPhone: true), e => links.Href(e.ReferenceType, e.ReferenceId) is { } href ? Ui.Link(e.ReferenceLabel ?? "", href) : Ui.TextOrNone(e.ReferenceLabel)),
        ],
        e => [new RowAction("eye", "Öffnen", $"/accounting/Entry?id={e.Id}")]);
        Table = Table with { EmptyIcon = "history" };
    }

    public async Task<IActionResult> OnPostCatalogAsync()
    {
        if (!CanBook)
        {
            return Forbid();
        }

        var count = await replay.ReplayAsync(AccountingModule.ModuleId, AccountingModule.SourceEvents, HttpContext.RequestAborted);
        Flash(count == 0 ? "Es gibt keine Rechnungen oder Zahlungen zu buchen." : $"{Ui.Plural(count, "Beleg", "Belege")} nachgebucht (jeder nur einmal).");
        return Redirect("/accounting");
    }

    private static readonly ListSpec<JournalEntry> Spec = new()
    {
        Id = "journal",
        Action = "/accounting",
        Label = "Journal",
        Noun = "Buchungen",
        SearchPlaceholder = "Buchungstext oder Beleg …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(e => EF.Functions.ILike(e.Text, like) || (e.ReferenceLabel != null && EF.Functions.ILike(e.ReferenceLabel, like)));
        },
        Filters =
        [
            new FilterSpec<JournalEntry>("quelle", "Quelle", [new("rechnungen", "Rechnungen und Zahlungen"), new("hand", "Von Hand")],
                (q, v) => v == "hand" ? q.Where(e => e.ReferenceType == null) : q.Where(e => e.ReferenceType == "invoicing.invoice")),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<JournalEntry>, bool, IOrderedQueryable<JournalEntry>>)>
        {
            ["number"] = ("Nummer", (q, d) => d ? q.OrderBy(e => e.Number) : q.OrderByDescending(e => e.Number)),
            ["date"] = ("Datum", (q, d) => d ? q.OrderBy(e => e.EntryDate).ThenBy(e => e.Number) : q.OrderByDescending(e => e.EntryDate).ThenByDescending(e => e.Number)),
        },
        DefaultSort = "number",
    };
}
