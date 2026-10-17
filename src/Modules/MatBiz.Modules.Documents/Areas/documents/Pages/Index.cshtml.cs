using MatBiz.Modules.Documents.Data;
using MatBiz.Modules.Documents.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Documents.Pages;

/// <summary>The documents of the tenant: a toolbar (search, filter, sort) above, the table, the pager directly below, the actions below it on the left.</summary>
[RequirePermission(DocumentsModule.Permissions.Read)]
public sealed class IndexModel(DocumentService documents, IPlatformContext platform) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(DocumentsModule.Permissions.Write);

    public bool IsFirst { get; private set; }

    public async Task OnGetAsync()
    {
        Head("Dokumente", platform.TenantName, ("Dokumente", null));
        var result = await ListBuilder.RunAsync(documents.Query(), Request, Spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        IsFirst = result.Toolbar.Total == 0;
        Table = TableModel.Of("document-table", "Dokumente", result.Items,
        [
            (new TableColumn("Dokument"), d => Ui.NameWithSub(d.Title, $"/documents/Details?id={d.Id}", d.FileName)),
            (new TableColumn("Art"), d => Ui.Text(Labels.Of(d.Kind))),
            (new TableColumn("Größe", Numeric: true, HideOnPhone: true), d => Ui.Text(Fmt.FileSize(d.Size))),
            (new TableColumn("Version", Numeric: true, HideOnPhone: true), d => Ui.Text(d.CurrentVersion.ToString(Fmt.Culture))),
            (new TableColumn("Geändert", HideOnPhone: true), d => Ui.Text(Fmt.Moment(d.UpdateDate))),
        ],
        d => CanWrite
            ? [new RowAction("download", "Herunterladen", $"/documents/Details?id={d.Id}&handler=Download"), new RowAction("edit", "Bearbeiten", $"/documents/Edit?id={d.Id}")]
            : [new RowAction("download", "Herunterladen", $"/documents/Details?id={d.Id}&handler=Download")]);
        Table = Table with { EmptyIcon = "file-text" };
    }

    private static readonly ListSpec<Document> Spec = new()
    {
        Id = "documents",
        Action = "/documents",
        Label = "Dokumente",
        Noun = "Dokumente",
        SearchPlaceholder = "Titel, Dateiname oder Schlagwort …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(d => EF.Functions.ILike(d.Title, like) || EF.Functions.ILike(d.FileName, like) || (d.Description != null && EF.Functions.ILike(d.Description, like)));
        },
        Filters =
        [
            new FilterSpec<Document>("art", "Art", ListBuilder.EnumOptions<DocumentKind>(Labels.Of), (q, v) => q.Where(d => d.Kind == Enum.Parse<DocumentKind>(v))),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<Document>, bool, IOrderedQueryable<Document>>)>
        {
            ["changed"] = ("Zuletzt geändert", (q, d) => d ? q.OrderBy(x => x.UpdateDate) : q.OrderByDescending(x => x.UpdateDate)),
            ["title"] = ("Titel", (q, d) => d ? q.OrderByDescending(x => x.Title) : q.OrderBy(x => x.Title)),
            ["size"] = ("Größe", (q, d) => d ? q.OrderBy(x => x.Size) : q.OrderByDescending(x => x.Size)),
        },
        DefaultSort = "changed",
    };
}
