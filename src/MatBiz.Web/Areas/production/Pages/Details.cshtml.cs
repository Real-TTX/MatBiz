using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production.Pages;

/// <summary>A production order (<c>/production/Details?id=</c>): its components with what is there of them, what is done, and the next step.</summary>
[RequireRight(ProductionModule.Read)]
public sealed class DetailsModel(ProductionOrderService orders, IRecordLinks links, IRecordContributions contributions, ICompanyReader companies, IBizHost host) : ProductionPage(host)
{
    private const string OrderTab = "order";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The revision the person saw when it pressed a button.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    public ProductionOrderDto Order { get; private set; } = null!;

    public RecordTabsModel Tabs { get; private set; } = null!;

    /// <summary>The page of the article; null for whoever may not open it.</summary>
    public string? ItemHref { get; private set; }

    /// <summary>The currency of the company.</summary>
    public string Currency { get; private set; } = string.Empty;

    public bool SeesCosts => orders.SeesCosts;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await orders.FindAsync(Id, ct) is not { } order)
        {
            return NotFound();
        }

        Order = order;
        ItemHref = links.HrefOf(new RecordRef(ProductionTabs.ItemType, order.ItemId));
        Currency = (await companies.CurrentAsync(ct)).Currency;
        Tabs = await RecordView.TabsAsync(
            contributions,
            new RecordRef(ProductionNames.OrderRecord, Id),
            [new RecordTabDto(OrderTab, Text.T("production.Record.Order"), ProductionModule.ProductionIcon, ProductionView.Order(Id), null)],
            OrderTab,
            ct);
        return Page();
    }

    public Task<IActionResult> OnPostStartAsync(CancellationToken ct) => DoAsync(() => orders.StartAsync(Id, Revision, ct), "production.Flash.Started");

    public Task<IActionResult> OnPostBomAsync(CancellationToken ct) => DoAsync(() => orders.RefreshBomAsync(Id, Revision, ct), "production.Flash.Refreshed");

    public Task<IActionResult> OnPostCloseAsync(CancellationToken ct) => DoAsync(() => orders.CloseAsync(Id, Revision, ct), "production.Flash.Closed");

    private Task<IActionResult> DoAsync(Func<Task<ProductionOrderDto>> action, string flash) => TryAsync(
        async () =>
        {
            try
            {
                Flash(Text.T(flash, (await action()).Number));
            }
            catch (BizConflictException)
            {
                FlashError(Text.T("production.Error.Conflict"));
            }

            return Redirect(ProductionView.Order(Id));
        },
        BackTo(ProductionView.Order(Id)));
}
