using MatBiz.Modules.Transfer.Data;
using MatBiz.Modules.Transfer.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Transfer.Pages;

/// <summary>Import &amp; Export: the sources one may export (a click downloads the CSV), the way to an import, and the last imports.</summary>
[RequirePermission(TransferModule.Permissions.Export)]
public sealed class IndexModel(TransferService transfer, IPlatformContext platform) : PageModelBase
{
    public IReadOnlyList<IExportSource> Sources { get; private set; } = [];

    public bool CanImport => transfer.Targets.Count > 0;

    public TableModel Jobs { get; private set; } = null!;

    public string ModuleName(string moduleId) => transfer.ModuleName(moduleId);

    public async Task OnGetAsync()
    {
        Head("Import & Export", platform.TenantName, ("Daten", null), ("Import & Export", null));
        Sources = transfer.Sources;
        var jobs = await transfer.Jobs().OrderByDescending(j => j.CreateDate).Take(20).ToListAsync(HttpContext.RequestAborted);
        Jobs = TableModel.Of("import-table", "Letzte Importe", jobs,
        [
            (new TableColumn("Datei"), j => Ui.NameWithSub(j.FileName, $"/transfer/Job?id={j.Id}", j.TargetLabel)),
            (new TableColumn("Zeilen", Numeric: true), j => Ui.Text(Fmt.Integer(j.Rows))),
            (new TableColumn("Importiert", Numeric: true, HideOnPhone: true), j => j.Status == ImportStatus.Done ? Ui.Text(Fmt.Integer(j.Imported)) : Ui.None),
            (new TableColumn("Fehler", Numeric: true, HideOnPhone: true), j => (j.Status == ImportStatus.Done ? j.Failed : j.Invalid) is var n and > 0 ? Ui.Pill(Fmt.Integer(n), "warn") : Ui.None),
            (new TableColumn("Datum", HideOnPhone: true), j => Ui.Text(Fmt.Moment(j.CreateDate))),
            (new TableColumn("Status"), j => Ui.Pill(Labels.Of(j.Status), Labels.Tone(j.Status))),
        ],
        j => [new RowAction("eye", "Öffnen", $"/transfer/Job?id={j.Id}")]);
        Jobs = Jobs with { EmptyIcon = "upload" };
    }

    /// <summary>A source as CSV (the right of the source is checked by the service).</summary>
    public async Task<IActionResult> OnGetExportAsync(string type)
        => await transfer.ExportAsync(type, HttpContext.RequestAborted) is { } file ? File(file.Content, "text/csv; charset=utf-8", file.FileName) : NotFound();
}

/// <summary>The German words of the module.</summary>
public static class Labels
{
    public static string Of(ImportStatus status) => status switch
    {
        ImportStatus.Uploaded => "Hochgeladen",
        ImportStatus.Checked => "Geprüft",
        _ => "Importiert",
    };

    public static string Tone(ImportStatus status) => status switch
    {
        ImportStatus.Uploaded => "plain",
        ImportStatus.Checked => "info",
        _ => "ok",
    };
}
