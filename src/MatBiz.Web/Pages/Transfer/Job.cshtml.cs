using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Transfer;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Transfer;

/// <summary>
/// Steps 2 and 3 of an import (<c>/transfer/job?id=</c>, K-21): the column of each field as a list of field and choice (made by the headers at the
/// upload), "Prüfen" (every row through the rules of the module, nothing saved), the counts and the first errors, "Importieren" and the errors as a
/// CSV file (<c>?handler=Errors</c>). Afterwards the result with the rows that were left out.
/// </summary>
[RequireRight(KernelRights.TransferImport)]
public sealed class JobModel(ITransfers transfers) : UiPageModel
{
    /// <summary>The value of a field without a column.</summary>
    public const int NoColumn = -1;

    /// <summary>The import.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The column of each field by its name (<see cref="NoColumn"/> or missing: not imported).</summary>
    [BindProperty]
    public Dictionary<string, int> Map { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The import.</summary>
    public ImportJobDto Job { get; private set; } = null!;

    /// <summary>Its target; null when it is gone or the person may no longer import into it.</summary>
    public ImportTargetDto? Target { get; private set; }

    /// <summary>The column of each field as the form shows it.</summary>
    public IReadOnlyDictionary<string, int> Current { get; private set; } = new Dictionary<string, int>();

    /// <summary>The choices of a field: none, then every column of the file.</summary>
    public IReadOnlyList<Choice> Columns { get; private set; } = [];

    /// <summary>The import can be tested (again).</summary>
    public bool CanCheck => Target is not null && Job.HasFile && Job.Status is ImportJobStatus.Uploaded or ImportJobStatus.Checked;

    /// <summary>The import can run.</summary>
    public bool CanRun => CanCheck && Job.Status == ImportJobStatus.Checked && Job.Valid > 0;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(keepPosted: false, ct) ? Page() : NotFound();

    public async Task<IActionResult> OnPostCheckAsync(CancellationToken ct)
    {
        try
        {
            await transfers.CheckAsync(Id, Map.Where(m => m.Value >= 0).ToDictionary(m => m.Key, m => m.Value, StringComparer.Ordinal), ct);
            return Redirect("/transfer/job?id=" + Id.ToString("D") + "#result");
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company" or "not_found"))
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await LoadAsync(keepPosted: true, ct) ? Page() : NotFound();
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
    }

    public async Task<IActionResult> OnPostRunAsync(CancellationToken ct)
    {
        try
        {
            var job = await transfers.RunAsync(Id, ct);
            Flash(Text.T("transfer.Run.Done", job.Imported, job.Failed));
            return Redirect(IndexModel.JobHref(job) + "#result");
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company" or "not_found"))
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await LoadAsync(keepPosted: false, ct) ? Page() : NotFound();
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
    }

    /// <summary>The errors as CSV: line, column, message.</summary>
    public async Task<IActionResult> OnGetErrorsAsync(CancellationToken ct)
    {
        if (await transfers.ErrorReportAsync(Id, ct) is not { } file)
        {
            return NotFound();
        }

        FileDownload.Prepare(Response, file);
        return File(file.Content, file.ContentType);
    }

    /// <summary>The label of a field in the person's language (its name when the target is gone); empty for the whole row.</summary>
    public string FieldLabel(string? field) =>
        field is null ? string.Empty : Target?.Fields.FirstOrDefault(f => f.Name == field)?.Label ?? field;

    private async Task<bool> LoadAsync(bool keepPosted, CancellationToken ct)
    {
        if (await transfers.FindAsync(Id, ct) is not { } job)
        {
            return false;
        }

        Job = job;
        Target = await transfers.TargetAsync(job.Target, ct);
        Current = keepPosted ? Map : job.Mapping;
        Columns =
        [
            new Choice(NoColumn.ToString(CultureInfo.InvariantCulture), Text.T("transfer.Map.None")),
            .. job.Headers.Select((h, i) => new Choice(
                i.ToString(CultureInfo.InvariantCulture),
                h.Length == 0 ? Text.T("transfer.Map.Column", i + 1) : h)),
        ];
        return true;
    }
}
