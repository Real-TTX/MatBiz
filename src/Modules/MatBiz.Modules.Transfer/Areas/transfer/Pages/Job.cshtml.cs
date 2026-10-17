using System.Globalization;
using MatBiz.Modules.Transfer.Data;
using MatBiz.Modules.Transfer.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Transfer.Pages;

/// <summary>Steps 2 and 3 of an import: match the columns, test, import; afterwards the result with the rows that did not fit.</summary>
[RequirePermission(TransferModule.Permissions.Import)]
public sealed class JobModel(TransferService transfer) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    /// <summary>The column of each field (by field name; -1 or missing = not imported).</summary>
    [BindProperty]
    public Dictionary<string, int> Map { get; set; } = [];

    public ImportJob Job { get; private set; } = null!;

    public IImportTarget? Target { get; private set; }

    public Dictionary<string, int> Current { get; private set; } = [];

    public List<SelectListItem> Columns { get; private set; } = [];

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostCheckAsync()
    {
        Error = await transfer.CheckAsync(Id, Map.Where(m => m.Value >= 0).ToDictionary(m => m.Key, m => m.Value), HttpContext.RequestAborted);
        if (Error is null)
        {
            return Redirect($"/transfer/Job?id={Id}#result");
        }

        return await LoadAsync(keepPosted: true) ? Page() : NotFound();
    }

    public async Task<IActionResult> OnPostRunAsync()
    {
        Error = await transfer.RunAsync(Id, HttpContext.RequestAborted);
        if (Error is null)
        {
            Flash("Der Import ist abgeschlossen.");
            return Redirect($"/transfer/Job?id={Id}");
        }

        return await LoadAsync() ? Page() : NotFound();
    }

    public async Task<IActionResult> OnGetErrorsAsync()
        => await transfer.ErrorReportAsync(Id, HttpContext.RequestAborted) is { } csv ? File(csv, "text/csv; charset=utf-8", $"import-{Id}-fehler.csv") : NotFound();

    private async Task<bool> LoadAsync(bool keepPosted = false)
    {
        if (await transfer.FindAsync(Id, HttpContext.RequestAborted) is not { } job)
        {
            return false;
        }

        Job = job;
        Target = transfer.Target(job.Target);
        Current = keepPosted ? Map : TransferService.MappingOf(job);
        Columns = [new SelectListItem("— nicht importieren —", "-1"), .. job.Headers.Select((h, i) => new SelectListItem(h.Length == 0 ? $"Spalte {i + 1}" : h, i.ToString(CultureInfo.InvariantCulture)))];
        ViewData["ActiveHref"] = "/transfer";
        var step = job.Status switch
        {
            ImportStatus.Uploaded => "Schritt 2 von 3: Spalten zuordnen und prüfen",
            ImportStatus.Checked => "Schritt 3 von 3: importieren",
            _ => "Abgeschlossen",
        };
        Head($"{job.TargetLabel}: {job.FileName}", step, ("Daten", null), ("Import & Export", "/transfer"), (job.FileName, null));
        return true;
    }
}
