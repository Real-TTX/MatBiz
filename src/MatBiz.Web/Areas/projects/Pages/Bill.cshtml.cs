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

/// <summary>Bills the open hours of a project (<c>/projects/Bill?id=</c>): the days and the lines to look at first, then the draft of the invoice.</summary>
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

    public ProjectDto Project { get; private set; } = null!;

    /// <summary>What would be billed; null when the days make no sense.</summary>
    public BillingPreviewDto? Preview { get; private set; }

    /// <summary>The ways hours become lines.</summary>
    public IReadOnlyList<Choice> Groupings { get; } = [.. Enum.GetValues<TimeGrouping>().Select(g => new Choice(g.ToString(), Text.T("projects.Grouping." + g)))];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(() => ShowAsync(ct), BackTo(ProjectView.Details(Id)));

    /// <summary>"Rechnungsentwurf anlegen": the draft, or the one that is there already.</summary>
    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var result = await billing.BillAsync(Id, new BillingInput(From, To, Grouping), ct);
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
            Preview = await billing.PreviewAsync(Id, new BillingInput(From, To, Grouping), ct);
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
