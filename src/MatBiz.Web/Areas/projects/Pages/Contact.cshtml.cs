using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Projects;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Projects.Pages;

/// <summary>The tab "Projekte" of a contact (<c>/projects/Contact?id=</c>, K-13). 404 for a contact the one who acts does not see.</summary>
[RequireRight(ProjectsModule.Read)]
public sealed class ContactModel(ProjectService projects, ICompanyReader companies, IRecordLinks links, IRecordContributions contributions, IBizHost host) : ProjectPageModel(host)
{
    /// <summary>How many the tab shows.</summary>
    public const int Rows = 50;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    public PageResult<ProjectDto> Items { get; private set; } = null!;

    /// <summary>The currency of the company.</summary>
    public string Currency { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(ProjectTabs.ContactType, Id), ProjectTabs.Contact, ct) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        Currency = (await companies.CurrentAsync(ct)).Currency;
        Items = await projects.ListAsync(
            new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [ProjectList.ContactFilter] = Id.ToString("D") } }, ct);
        return Page();
    }
}
