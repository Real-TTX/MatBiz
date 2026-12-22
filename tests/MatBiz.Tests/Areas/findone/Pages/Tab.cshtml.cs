using MatBiz.Contracts.Records;
using MatBiz.Kernel.Records;
using MatBiz.Sample;
using MatBiz.Tests.Records;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Tests.Areas.FindOne.Pages;

/// <summary>
/// The tab the test module <c>findone</c> adds to a note of the sample (K-13): a page in the area of the module that adds it, which draws the
/// note's head and tab bar with <c>_RecordHead</c> and answers 404 when the note is not there for the one who acts.
/// </summary>
public sealed class TabModel(IRecordLinks links, IRecordContributions contributions) : PageModel
{
    public RecordHeadModel Head { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(SampleModule.NoteType, id), FindOneModule.TabKey, ct) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        return Page();
    }
}
