using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Service.Pages.Orders;

/// <summary>
/// Hours or material of a service order (<c>/service/Orders/Item?id=</c> the order, <c>&amp;kind=Labor|Material</c> for new ones, <c>&amp;item=</c> to change one). "Speichern und nächste" comes back for
/// the same day. Once the order is done only the day, the text and the price can be corrected.
/// </summary>
[RequireRight(ServiceModule.Write)]
public sealed class ItemModel(ServiceOrderService orders, IItemReader items, IModules modules, IBizHost host) : ServicePageModel(host)
{
    /// <summary>How many articles the picker offers at once.</summary>
    private const int PickSize = 20;

    private readonly IBizHost _host = host;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public ServiceItemKind Kind { get; set; }

    /// <summary>What is changed; null for new hours or material.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Item { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public Guid? ItemId { get; set; }

    [BindProperty]
    public string? Quantity { get; set; }

    [BindProperty]
    public string? UnitPrice { get; set; }

    [BindProperty]
    public DateOnly? WorkDate { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public long? Worker { get; set; }

    public ServiceOrderDto Order { get; private set; } = null!;

    /// <summary>The article that is chosen.</summary>
    public IReadOnlyList<Choice> Items { get; private set; } = [];

    public IReadOnlyList<Choice> Persons { get; private set; } = [];

    /// <summary>Whether the order is done, so what was used is fixed.</summary>
    public bool IsDone => Order.Status == ServiceOrderStatus.Done;

    /// <summary>The price of an hour from the settings.</summary>
    public decimal? HourlyRate => orders.HourlyRate;

    /// <summary>Whether articles can be chosen.</summary>
    public bool ItemsOn => modules.IsOn(ModuleIds.Items, _host.Actor.CompanyId) && Has("items.read");

    public Task<IActionResult> OnGetAsync(DateOnly? day, long? person, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await orders.FindAsync(Id, ct) is not { } order)
            {
                return NotFound();
            }

            if (Item is { } known)
            {
                if (order.Items.FirstOrDefault(i => i.Id == known) is not { } item)
                {
                    return NotFound();
                }

                (Kind, Revision, ItemId, Quantity, UnitPrice) = (item.Kind, item.Revision, item.ItemId, ServiceView.QuantityField(item.Quantity), ServiceView.PriceField(item.UnitPrice));
                (WorkDate, Description, Worker) = (item.WorkDate, item.Description, item.PersonId);
            }
            else
            {
                (WorkDate, Worker) = (day ?? await orders.TodayAsync(ct), person ?? PersonId);
            }

            // nothing is booked on a closed order, whatever tab still shows the button
            return order.Status is ServiceOrderStatus.Billed or ServiceOrderStatus.Cancelled || (Item is null && order.Status == ServiceOrderStatus.Done)
                ? Redirect(ServiceView.Order(Id))
                : await ShowAsync(ct);
        },
        BackTo(ServiceModule.OrderPages));

    public Task<IActionResult> OnPostAsync(bool next, CancellationToken ct) => TryAsync(
        async () =>
        {
            var (quantity, price) = (Number(Quantity, nameof(Quantity)), Number(UnitPrice, nameof(UnitPrice)));
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            var input = new ServiceOrderItemInput
            {
                Id = ChosenId,
                Revision = Revision,
                Kind = Kind,
                WorkDate = WorkDate,
                Description = Description,
                Quantity = quantity ?? 0m,
                UnitPrice = price,
                ItemId = Kind == ServiceItemKind.Material ? ItemId : null,
                PersonId = Kind == ServiceItemKind.Labor ? Worker : null,
            };
            if (Item is { } known)
            {
                await orders.ChangeItemAsync(Id, known, input, ct);
                Flash(Text.T("service.Flash.ItemSaved"));
                return Redirect(ServiceView.Order(Id));
            }

            // the order books it once; only one that is gone again has used up its id
            return await MakeAsync(
                async () =>
                {
                    var made = (await orders.AddItemAsync(Id, input, ct)).Items.FirstOrDefault(i => i.Id == ChosenId);
                    if (made is not null && !IsWhatWasSent(made, input))
                    {
                        // the answer to the first try got lost, and then something was changed: what is booked is shown, so the change is made there
                        FlashError(Text.T("service.Error.BookedBefore", ServiceView.Quantity(made)));
                        return Redirect(ServiceView.Item(Id, Kind, made.Id));
                    }

                    Flash(Kind == ServiceItemKind.Labor ? Text.T("service.Flash.HoursBooked", ServiceView.Hours(input.Quantity)) : Text.T("service.Flash.MaterialBooked", made?.Description ?? string.Empty));
                    return Redirect(next ? ServiceView.Item(Id, Kind, day: WorkDate, person: Kind == ServiceItemKind.Labor ? Worker : null) : ServiceView.Order(Id));
                },
                _ => Task.FromResult<IActionResult?>(null));
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field == nameof(ServiceOrderItemInput.PersonId) ? nameof(Worker) : ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    public Task<IActionResult> OnPostRemoveAsync(CancellationToken ct) => Item is not { } known
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => orders.RemoveItemAsync(Id, known, Revision, ct), Text.T("service.Flash.ItemRemoved"), ServiceView.Order(Id));

    /// <summary>The articles the picker offers.</summary>
    public async Task<IActionResult> OnGetItemsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        if (!ItemsOn)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var number = Math.Clamp(page ?? 1, 1, 100);
        var found = await items.SearchAsync(q ?? string.Empty, Math.Min((number * PickSize) + 1, 100), null, ct);
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickSize).Take(PickSize).Select(i => new { value = i.AppId.ToString("D"), name = Named(i), description = i.UnitLabel }),
            more = found.Count > number * PickSize,
        });
    }

    /// <summary>Whether a booking has what the form said; what the form left out was filled in and counts as said.</summary>
    private static bool IsWhatWasSent(ServiceOrderItemDto made, ServiceOrderItemInput sent) =>
        made.Kind == sent.Kind && made.Quantity == sent.Quantity && made.ItemId == sent.ItemId && (sent.WorkDate is null || made.WorkDate == sent.WorkDate)
        && (sent.UnitPrice is null || made.UnitPrice == sent.UnitPrice) && (sent.PersonId is null || made.PersonId == sent.PersonId)
        && (string.IsNullOrWhiteSpace(sent.Description) || Lines(made.Description) == Lines(sent.Description));

    private static string? Lines(string? text) => text?.Trim().ReplaceLineEndings("\n");

    private static string Named(ItemRef item) => item.Number + " \u00b7 " + item.Name;

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await orders.FindAsync(Id, ct) is not { } order)
        {
            return NotFound();
        }

        Order = order;
        if (ItemId is { } item)
        {
            Items = [new Choice(item.ToString("D"), await items.FindAsync(item, ct) is { } found ? Named(found) : Text.T("service.Item.Unknown"))];
        }

        if (Kind == ServiceItemKind.Labor)
        {
            var persons = await EditModel.PersonsAsync(orders, Item is null ? null : Worker, order.Items.FirstOrDefault(i => i.Id == Item)?.PersonName, ct);
            Worker = persons.Any(p => p.Value == Worker?.ToString(System.Globalization.CultureInfo.InvariantCulture)) ? Worker : null;

            // only an administrator who works here without being a member books hours of nobody
            Persons = Worker is null ? persons : [.. persons.Where(p => p.Value.Length > 0)];
        }

        NewKey();
        return Page();
    }
}
