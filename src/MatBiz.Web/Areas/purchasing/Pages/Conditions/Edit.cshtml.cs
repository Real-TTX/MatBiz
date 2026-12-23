using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages.Conditions;

/// <summary>
/// A condition as a page of its own (<c>/purchasing/Conditions/Edit</c>): new (<c>?item=</c> and <c>?supplier=</c> choose already), change, delete. It goes
/// back where it was opened from (<c>?from=item</c>, <c>?from=supplier</c>). <c>?handler=Items</c> and <c>?handler=Suppliers</c> answer its pickers.
/// </summary>
[RequireRight(PurchasingModule.Conditions)]
public sealed class EditModel(ConditionService conditions, IContactReader contacts, IItemReader items, ICompanyReader companies, IBizHost host) : PurchasingPage(host)
{
    /// <summary>How many a picker offers at once.</summary>
    private const int PickSize = 20;

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? From { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty(SupportsGet = true, Name = "supplier")]
    public Guid? SupplierId { get; set; }

    [BindProperty(SupportsGet = true, Name = "item")]
    public Guid? ItemId { get; set; }

    [BindProperty]
    public string? SupplierSku { get; set; }

    [BindProperty]
    public string? Price { get; set; }

    [BindProperty]
    public string? Currency { get; set; }

    [BindProperty]
    public string? MinQuantity { get; set; }

    [BindProperty]
    public string? LeadTimeDays { get; set; }

    [BindProperty]
    public bool IsPreferred { get; set; }

    /// <summary>The condition as it is stored; null for a new one.</summary>
    public SupplierConditionDto? Stored { get; private set; }

    /// <summary>The chosen supplier.</summary>
    public ContactRef? Supplier { get; private set; }

    /// <summary>The chosen item.</summary>
    public ItemRef? Item { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        if (Stored is { } c)
        {
            (Revision, SupplierSku, Currency, IsPreferred) = (c.Revision, c.SupplierSku, c.Currency, c.IsPreferred);
            (Price, MinQuantity, LeadTimeDays) = (DocumentFormat.Price(c.Price, Language), DocumentFormat.Quantity(c.MinQuantity, Language), DocumentFormat.Whole(c.LeadTimeDays));
        }
        else
        {
            (Currency, MinQuantity) = ((await companies.CurrentAsync(ct)).Currency, "1");
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var input = new SupplierConditionInput
        {
            Id = Id,
            SupplierId = SupplierId ?? Guid.Empty,
            ItemId = ItemId ?? Guid.Empty,
            SupplierSku = SupplierSku,
            Price = ReadNumber(Price, nameof(Price)),
            Currency = Currency,
            MinQuantity = ReadNumber(MinQuantity, nameof(MinQuantity)),
            LeadTimeDays = ReadWhole(LeadTimeDays, nameof(LeadTimeDays)),
            IsPreferred = IsPreferred,
            Revision = Revision,
        };
        SupplierConditionDto? saved = null;
        if (!await TryFormAsync(async () => saved = await conditions.SaveAsync(input, ct: ct)))
        {
            return await LoadAsync(ct) ? Page() : NotFound();
        }

        Flash(Text.T(Id is null ? "purchasing.Conditions.Created" : "purchasing.Conditions.Saved"));
        return Redirect(Back(saved!.SupplierId, saved.ItemId));
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct) || Stored is not { } stored)
        {
            return NotFound();
        }

        if (!await TryFormAsync(() => conditions.DeleteAsync(stored.Id, Revision, ct)))
        {
            return Page();
        }

        Flash(Text.T("purchasing.Conditions.Deleted"));
        return Redirect(Back(stored.SupplierId, stored.ItemId));
    }

    /// <summary>The items the picker offers.</summary>
    public async Task<IActionResult> OnGetItemsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        var number = Math.Max(1, page ?? 1);
        var found = await items.SearchAsync(q ?? string.Empty, Math.Min((number * PickSize) + 1, 100), null, ct);
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickSize).Take(PickSize).Select(i => new { value = i.AppId.ToString("D"), name = Named(i), description = i.UnitLabel }),
            more = found.Count > number * PickSize,
        });
    }

    /// <summary>The suppliers the picker offers.</summary>
    public async Task<IActionResult> OnGetSuppliersAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        var number = Math.Max(1, page ?? 1);
        var found = await contacts.SearchAsync(q, ContactRole.Supplier, Math.Min((number * PickSize) + 1, 500), ct);
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickSize).Take(PickSize)
                .Select(c => new { value = c.AppId.ToString("D"), name = c.Name, description = string.IsNullOrEmpty(c.City) ? c.Number : c.Number + " \u00b7 " + c.City }),
            more = found.Count > number * PickSize,
        });
    }

    /// <summary>Where the page goes back to.</summary>
    public string Back(Guid? supplier, Guid? item) => From switch
    {
        "item" when item is { } id => PurchasingView.ItemHref(id),
        "supplier" when supplier is { } id => PurchasingView.SupplierHref(id),
        _ => "/purchasing/Conditions",
    };

    public IReadOnlyList<Choice> ChosenSupplier => Supplier is { } s ? [new Choice(s.AppId.ToString("D"), s.Name)] : [];

    public IReadOnlyList<Choice> ChosenItem => Item is { } i ? [new Choice(i.AppId.ToString("D"), Named(i))] : [];

    private static string Named(ItemRef item) => item.Number + " \u00b7 " + item.Name;

    /// <summary>As <see cref="PurchasingPage.TryAsync"/>; supplier and item are bound under short names.</summary>
    private Task<bool> TryFormAsync(Func<Task> action) => TryAsync(async () =>
    {
        try
        {
            await action();
        }
        catch (BizException ex) when (ex.Field is nameof(SupplierConditionInput.SupplierId) or nameof(SupplierConditionInput.ItemId))
        {
            throw new BizException(ex.Code, ex.TextKey, [.. ex.Args]) { Field = ex.Field == nameof(SupplierConditionInput.ItemId) ? "item" : "supplier" };
        }
    });

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        Stored = Id is { } id ? await conditions.GetAsync(id, ct) : null;
        if (Stored is { } stored)
        {
            (SupplierId, ItemId) = (stored.SupplierId, stored.ItemId);
        }

        Supplier = SupplierId is { } supplier ? await contacts.FindAsync(supplier, ct) : null;
        Item = ItemId is { } item ? await items.FindAsync(item, ct) : null;
        return Id is null || Stored is not null;
    }
}
