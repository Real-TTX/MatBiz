using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Projects;
using MatBiz.Domain.Projects;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Projects.Pages;

/// <summary>
/// Bills the open hours of a project (<c>/projects/Bill?id=</c>): the days and the lines to look at first, then the draft of the invoice. What stands in the fields is billed, and only
/// when it is what was shown: after a change of the fields, or of the hours meanwhile, the new preview comes first.
/// </summary>
[RequireRight(ProjectsModule.Bill)]
public sealed class BillModel(ProjectService projects, ProjectBillingService billing, IBizHost host) : ProjectPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    [BindProperty(SupportsGet = true)]
    public TimeGrouping? Grouping { get; set; }

    /// <summary>What the person saw when the form was sent (<see cref="Seen"/>).</summary>
    [BindProperty]
    public string? Shown { get; set; }

    /// <summary>The person saw that another invoice names the project, and bills the hours all the same.</summary>
    [BindProperty]
    public bool Again { get; set; }

    /// <summary>Something else would be billed than the person saw: they look at it once more.</summary>
    public bool HasChanged { get; private set; }

    public ProjectDto Project { get; private set; } = null!;

    /// <summary>What would be billed; null when the days make no sense.</summary>
    public BillingPreviewDto? Preview { get; private set; }

    /// <summary>The ways hours become lines.</summary>
    public IReadOnlyList<Choice> Groupings { get; } = [.. Enum.GetValues<TimeGrouping>().Select(g => new Choice(g.ToString(), Text.T("projects.Grouping." + g)))];

    private BillingInput Input => new(From, To, Grouping);

    /// <summary>A preview in short: its days, its lines and its sums.</summary>
    public static string Seen(BillingPreviewDto preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return string.Create(CultureInfo.InvariantCulture, $"{preview.From:yyyy-MM-dd}_{preview.To:yyyy-MM-dd}_{preview.Grouping}_{preview.Lines.Count}_{preview.Hours:0.00}_{preview.Amount:0.00}");
    }

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(() => ShowAsync(ct), BackTo(ProjectView.Details(Id)));

    /// <summary>"Vorschau aktualisieren": the page anew with what stands in the fields.</summary>
    public Task<IActionResult> OnPostPreviewAsync(CancellationToken ct) => ModelState.IsValid
        ? Task.FromResult<IActionResult>(Redirect(ProjectView.Bill(Id, Input)))
        : TryAsync(() => ShowAsync(ct), BackTo(ProjectView.Details(Id)));

    /// <summary>"Rechnungsentwurf anlegen": the draft, or the one that is there already.</summary>
    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            // while a draft is there it is the answer, whatever stands in the fields
            var preview = await billing.PreviewAsync(Id, Input, ct);
            if (preview.DraftId is null && Seen(preview) != Shown)
            {
                HasChanged = preview.Lines.Count > 0;
                return await ShowAsync(ct);
            }

            var result = await billing.BillAsync(Id, Input with { Again = Again }, ct);
            Flash(Text.T(result.Existing ? "projects.Flash.DraftThere" : "projects.Flash.Billed", ProjectView.Hours(result.Run.Hours)));
            return Redirect("/Open/invoicing.invoice/" + result.Run.DocumentId.ToString("D"));
        },
        ex =>
        {
            AddError(ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await projects.GetAsync(Id, ct) is not { } project)
        {
            return NotFound();
        }

        Project = project;
        Grouping ??= billing.DefaultGrouping;
        try
        {
            Preview = await billing.PreviewAsync(Id, Input, ct);
        }
        catch (BizException ex) when (ex.Field is not null)
        {
            if (ModelState.IsValid)
            {
                AddError(ex.Field, Said(ex));
            }
        }

        return Page();
    }
}
