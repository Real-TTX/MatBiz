using MatBiz.Contracts.Sample;
using MatBiz.Sample.Business;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Sample.Pages;

/// <summary>The notes of the sample module: the page asks the service and shows DTOs.</summary>
public sealed class IndexModel(SampleService notes) : PageModel
{
    public IReadOnlyList<SampleNoteDto> Notes { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct) => Notes = await notes.ListAsync(ct);
}
