using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Sales.Pages;

/// <summary>
/// The tab "Angebote &amp; Aufträge" of a contact (<c>/sales/Contact?id=</c>, K-13): its newest quotes and orders, each for whoever may read them,
/// with the way to all of them. 404 for a contact the one who acts does not see, 403 without the right to either.
/// </summary>
public sealed class ContactModel(IDocuments documents, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PageModel
{
    /// <summary>How many of each kind the tab shows.</summary>
    public const int Rows = 10;

    /// <summary>One kind of document of the contact.</summary>
    /// <param name="Type">The type.</param>
    /// <param name="Items">The newest ones.</param>
    /// <param name="Count">How many there are.</param>
    public sealed record Kind(DocumentTypeDto Type, IReadOnlyList<DocumentListItem> Items, int Count);

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    public IReadOnlyList<Kind> Kinds { get; private set; } = [];

    public string Language => BizLanguages.Normalize(host.Actor.Language);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var types = (await documents.TypesAsync(ct)).Where(t => t.Id is SalesDocuments.Quote or SalesDocuments.Order).ToList();
        if (types.Count == 0)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (await RecordView.HeadAsync(links, contributions, new RecordRef("contacts.contact", Id), "sales.documents", ct) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        var kinds = new List<Kind>();
        foreach (var type in types)
        {
            var page = await documents.ListAsync(new DocumentQuery(type.Id, ContactId: Id, Page: new PageQuery(1, Rows)), ct);
            kinds.Add(new Kind(type, page.Items, page.Matching));
        }

        Kinds = kinds;
        return Page();
    }
}
