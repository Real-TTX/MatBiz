using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>
/// The tab "Einkauf" of a supplier (<c>/purchasing/Supplier?id=</c>, K-13): what is known of it, its orders and what can be bought there. 404 for a contact
/// that is no supplier.
/// </summary>
[RequireRight(PurchasingModule.Read)]
public sealed class SupplierModel(ConditionService conditions, IDocuments documents, IContactReader contacts, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PurchasingPage(host)
{
    /// <summary>How many orders the tab shows.</summary>
    public const int Rows = 10;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The head of the contact with its tabs; null for whoever may read purchasing but no contacts.</summary>
    public RecordHeadModel? Head { get; private set; }

    public ContactRef Contact { get; private set; } = null!;

    public SupplierProfileDto Profile { get; private set; } = null!;

    public IReadOnlyList<SupplierConditionDto> Conditions { get; private set; } = [];

    /// <summary>The type of the orders.</summary>
    public DocumentTypeDto? OrderType { get; private set; }

    /// <summary>The newest orders.</summary>
    public IReadOnlyList<DocumentListItem> Orders { get; private set; } = [];

    /// <summary>How many orders there are.</summary>
    public int OrderCount { get; private set; }

    public bool CanManage => conditions.CanManage;

    /// <summary>The language of the page.</summary>
    public string Culture => Language;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await contacts.FindAsync(Id, ct) is not { IsSupplier: true } contact)
        {
            return NotFound();
        }

        Contact = contact;
        Head = await RecordView.HeadAsync(links, contributions, new RecordRef(PurchasingModule.ContactType, Id), PurchasingTabs.Supplier, ct);
        Profile = await conditions.ProfileAsync(Id, ct);
        Conditions = await conditions.OfSupplierAsync(Id, ct);
        OrderType = (await documents.TypesAsync(ct)).FirstOrDefault(t => t.Id == PurchasingDocuments.Order);
        if (OrderType is not null)
        {
            var page = await documents.ListAsync(new DocumentQuery(PurchasingDocuments.Order, ContactId: Id, Page: new PageQuery(1, Rows)), ct);
            (Orders, OrderCount) = (page.Items, page.Matching);
        }

        return Page();
    }
}
