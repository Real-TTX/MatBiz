using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company;

/// <summary>
/// The stationery of the company (<c>/Company/Stationery</c>, V-07): design, place and size of the logo, accent, signature and footer, with a
/// sample invoice drawn in the saved look (<c>?handler=Sample</c>). The logo itself is on the tab "Logo".
/// </summary>
public sealed class StationeryModel(IBizHost host, ICompanyReader reader, StationeryService stationery) : CompanyPageModel(host, reader)
{
    [BindProperty]
    public string? Design { get; set; }

    [BindProperty]
    public string? Layout { get; set; }

    [BindProperty]
    public string? LogoSize { get; set; }

    [BindProperty]
    public string? AccentColor { get; set; }

    [BindProperty]
    public string? Signature { get; set; }

    /// <summary>The columns of the footer (four fields).</summary>
    [BindProperty]
    public List<string?> Footer { get; set; } = [];

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The placeholders the footer may use, for the hint.</summary>
    public string Placeholders { get; private set; } = string.Empty;

    /// <summary>The revision of the saved stationery, so the sample is fetched anew after a change.</summary>
    public long SavedRevision { get; private set; }

    public IReadOnlyList<Choice> Designs => Choices(StationeryChoices.Designs, "company.Stationery.Design.");

    public IReadOnlyList<Choice> Layouts => Choices(StationeryChoices.Layouts, "company.Stationery.Layout.");

    public IReadOnlyList<Choice> LogoSizes => Choices(StationeryChoices.LogoSizes, "company.Stationery.LogoSize.");

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        var saved = await ReadAsync(ct);
        (Design, Layout, LogoSize, AccentColor, Signature, Revision) = (saved.Design, saved.Layout, saved.LogoSize, saved.AccentColor, saved.Signature, saved.Revision);
        var columns = saved.FooterColumns.Count > 0 ? saved.FooterColumns : saved.DefaultFooterColumns;
        Footer = [.. Enumerable.Range(0, StationeryChoices.MaxFooterColumns).Select(i => i < columns.Count ? columns[i] : null)];
        return Page();
    }

    /// <summary>The sample invoice in the saved look, as PNG (only for whoever may see the page).</summary>
    public async Task<IActionResult> OnGetSampleAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        var saved = await stationery.GetAsync(ct);
        Response.Headers.CacheControl = "private, no-cache";
        return File(await stationery.SampleAsync(saved.ToInput(), ct: ct), "image/png");
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        try
        {
            var input = new StationeryInput
            {
                Design = Design,
                Layout = Layout,
                LogoSize = LogoSize,
                AccentColor = AccentColor,
                Signature = Signature,
                FooterColumns = [.. Footer.Select(c => c ?? string.Empty)],
            };
            await stationery.SaveAsync(input, Revision, ct);
        }
        catch (BizException ex)
        {
            await ReadAsync(ct);
            Show(ex);
            return Page();
        }

        Flash(Text.T("company.Stationery.Saved"));
        return Redirect("/Company/Stationery");
    }

    private async Task<StationeryDto> ReadAsync(CancellationToken ct)
    {
        var saved = await stationery.GetAsync(ct);
        Placeholders = string.Join(", ", saved.FooterPlaceholders.Select(p => "{" + p + "}"));
        SavedRevision = saved.Revision;
        return saved;
    }

    private static List<Choice> Choices(IReadOnlyList<string> keys, string prefix) => [.. keys.Select(k => new Choice(k, Text.T(prefix + k)))];
}
