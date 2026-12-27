using MatBiz.Contracts;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>The procedure documentation (<c>/tax/Procedure</c>): what it would say now, what the company still has to add, and the versions there are. Who audits reads it, who manages the tax writes it.</summary>
[RequireRight(TaxModule.Read)]
public sealed class ProcedureModel(ProcedureService procedure, ICompanyClock clock, IBizHost host) : TaxPageModel(host)
{
    private readonly string _timeZone = host.Actor.TimeZone;

    [BindProperty]
    public DateOnly? ValidFrom { get; set; }

    /// <summary>The last version the person saw: a form that is sent twice makes one.</summary>
    [BindProperty]
    public int After { get; set; }

    /// <summary>The sections.</summary>
    public IReadOnlyList<ProcedureSectionDto> Sections { get; private set; } = [];

    /// <summary>The versions, the newest first.</summary>
    public IReadOnlyList<ProcedureVersionDto> Versions { get; private set; } = [];

    /// <summary>A moment, at the time of the one who looks.</summary>
    public string Moment(DateTime utc) => HomeClock.Local(utc, _timeZone).ToString("g", HomeClock.CultureOf(Language));

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(() => ShowAsync(ct));

    /// <summary>Makes a version.</summary>
    public Task<IActionResult> OnPostGenerateAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var version = await procedure.GenerateAsync(new ProcedureVersionInput(ValidFrom, After), ct);
            Flash(Text.T("tax.Flash.ProcedureVersion", version.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            return Redirect(TaxView.ProcedurePage);
        },
        () => ShowAsync(ct));

    /// <summary>The PDF of a version.</summary>
    public Task<IActionResult> OnGetFileAsync(Guid id, CancellationToken ct) => RunAsync(async () =>
    {
        var file = await procedure.FileAsync(id, ct);
        FileDownload.Prepare(Response, file);
        return new FileStreamResult(file.Content, file.ContentType);
    });

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Sections = await procedure.OutlineAsync(ct);
        Versions = await procedure.VersionsAsync(ct);
        ValidFrom ??= await clock.TodayAsync(ct);
        return Page();
    }
}
