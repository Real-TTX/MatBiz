using MatBiz.Contracts;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Items;
using MatBiz.Domain;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Assistant;
using MatBiz.Web.Fields;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Items.Pages;

/// <summary>The form of an item as a page of its own: new (without id), change, delete. A service hides what only goods have.</summary>
[RequireRight(ItemsModule.Write)]
public sealed class EditModel(ItemService items, CategoryService categories, ICustomFields customFields, ITextSuggester texts) : UiPageModel
{
    /// <summary>The item; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The id a new item will get, so that a suggestion taken before it is saved is in its history (C-06).</summary>
    [BindProperty]
    public Guid? NewId { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The name the item had when the form was shown (the heading).</summary>
    [BindProperty]
    public string? Shown { get; set; }

    [BindProperty]
    public string Kind { get; set; } = nameof(ItemKind.Goods);

    [BindProperty]
    public string? Number { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string Status { get; set; } = nameof(ItemStatus.Active);

    [BindProperty]
    public string? ShortDescription { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public string? CategoryId { get; set; }

    [BindProperty]
    public string? Unit { get; set; }

    [BindProperty]
    public string? SalesPrice { get; set; }

    [BindProperty]
    public string PriceMode { get; set; } = nameof(Domain.PriceMode.Net);

    [BindProperty]
    public string? PurchasePrice { get; set; }

    [BindProperty]
    public string? RateClass { get; set; }

    [BindProperty]
    public bool TracksStock { get; set; } = true;

    [BindProperty]
    public string? Gtin { get; set; }

    [BindProperty]
    public string? WeightKg { get; set; }

    [BindProperty]
    public string? LengthCm { get; set; }

    [BindProperty]
    public string? WidthCm { get; set; }

    [BindProperty]
    public string? HeightCm { get; set; }

    [BindProperty]
    public string? PackagingUnit { get; set; }

    [BindProperty]
    public string? Manufacturer { get; set; }

    [BindProperty]
    public string? ManufacturerNumber { get; set; }

    [BindProperty]
    public string? CustomsTariff { get; set; }

    [BindProperty]
    public string? CountryOfOrigin { get; set; }

    [BindProperty]
    public string? Tags { get; set; }

    [BindProperty]
    public string? Remarks { get; set; }

    /// <summary>The number a new item would get (a hint at the field).</summary>
    public string? NextNumber { get; private set; }

    public bool SeesPurchasePrices => items.SeesPurchasePrices;

    public bool CanDelete => items.CanDelete && Id is not null;

    public IReadOnlyList<Choice> Kinds { get; } = [new(nameof(ItemKind.Goods), ItemView.Kind(ItemKind.Goods)), new(nameof(ItemKind.Service), ItemView.Kind(ItemKind.Service))];

    public IReadOnlyList<Choice> States { get; } = [.. Enum.GetValues<ItemStatus>().Select(s => new Choice(s.ToString(), ItemView.Status(s)))];

    public IReadOnlyList<Choice> PriceModes { get; } = [.. Enum.GetValues<PriceMode>().Select(m => new Choice(m.ToString(), ItemView.PriceMode(m)))];

    public IReadOnlyList<Choice> Units { get; private set; } = [];

    public IReadOnlyList<Choice> RateClasses { get; private set; } = [];

    public IReadOnlyList<Choice> Categories { get; private set; } = [];

    /// <summary>The custom fields of the form.</summary>
    public CustomFieldFormDto? Custom { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            if (await items.GetAsync(id, ct) is not { } item)
            {
                return NotFound();
            }

            Fill(item);
            await LoadAsync(item.Unit, ct);
            Custom = await customFields.FormAsync(ItemsModule.ItemType, item.CustomFields?.GetRawText(), ct: ct);
            return Page();
        }

        NewId = Guid.CreateVersion7();
        var defaults = await items.DefaultsAsync(ct);
        (RateClass, PriceMode) = (defaults.RateClass, defaults.PriceMode.ToString());
        Kind = Request.Query.TryGetValue("kind", out var kind) && kind.ToString() is nameof(ItemKind.Goods) or nameof(ItemKind.Service) ? kind.ToString() : defaults.Kind.ToString();
        Unit = Kind == nameof(ItemKind.Service) ? defaults.ServiceUnit : defaults.GoodsUnit;

        await LoadAsync(null, ct);
        Custom = await customFields.FormAsync(ItemsModule.ItemType, null, ct: ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var posted = CustomFieldForm.Read(Request.Form);
        var input = Input(posted);
        if (input is null)
        {
            return await AgainAsync(posted, ct);
        }

        try
        {
            var saved = Id is { } id ? await items.UpdateAsync(id, input, Revision, ct) : await items.CreateAsync(input with { Id = await FreeIdAsync(ct) }, ct);
            Flash(Text.T(Id is null ? "items.Created" : "items.Saved", saved.Number));
            return Redirect("/items/Details?id=" + saved.Id);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await AgainAsync(posted, ct);
        }
    }

    /// <summary>The id of the form; null when it was saved before (Back, then saved again): that makes another item.</summary>
    private async Task<Guid?> FreeIdAsync(CancellationToken ct) => NewId is { } id && await items.GetAsync(id, ct) is null ? id : null;

    /// <summary>"Text vorschlagen" at the description (C-06): name and text of the item are asked about; nothing is saved.</summary>
    public Task<IActionResult> OnPostSuggestAsync([FromQuery] string? act, [FromQuery] Guid? proposal, CancellationToken ct) => TextSuggestions.AnswerAsync(
        this, texts, nameof(Description), act, proposal,
        () => new TextSuggestionInput(ProposalKind.ItemDescription)
        {
            Subject = Name,
            Text = string.IsNullOrWhiteSpace(Description) ? ShortDescription : Description,
            TargetType = ItemsModule.ItemType,
            TargetId = Id ?? NewId,
        },
        text => Description = text,
        () => AgainAsync(CustomFieldForm.Read(Request.Form), ct),
        ct);

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await items.DeleteAsync(id, Revision, ct);
        }
        catch (BizException ex)
        {
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
            return await AgainAsync(CustomFieldForm.Read(Request.Form), ct);
        }

        Flash(Text.T("items.Deleted"));
        return Redirect("/items");
    }

    /// <summary>The input of the form; null when a number cannot be read (the errors stand at their fields).</summary>
    private ItemInput? Input(IReadOnlyDictionary<string, string[]> posted)
    {
        var ok = true;
        decimal? Read(string? text, string field)
        {
            var value = ItemView.Parse(text, out var valid);
            if (!valid)
            {
                AddError(field, Text.T("items.Error.Number"));
                ok = false;
            }

            return value;
        }

        var input = new ItemInput
        {
            Number = Number,
            Kind = Enum.TryParse<ItemKind>(Kind, out var kind) ? kind : ItemKind.Goods,
            Status = Enum.TryParse<ItemStatus>(Status, out var status) ? status : ItemStatus.Active,
            Name = Name,
            ShortDescription = ShortDescription,
            Description = Description,
            CategoryId = Guid.TryParse(CategoryId, out var category) ? category : null,
            Unit = Unit,
            SalesPrice = Read(SalesPrice, nameof(SalesPrice)),
            PriceMode = Enum.TryParse<PriceMode>(PriceMode, out var mode) ? mode : null,
            PurchasePrice = Read(PurchasePrice, nameof(PurchasePrice)),
            RateClass = RateClass,
            TracksStock = TracksStock,
            Gtin = Gtin,
            WeightKg = Read(WeightKg, nameof(WeightKg)),
            LengthCm = Read(LengthCm, nameof(LengthCm)),
            WidthCm = Read(WidthCm, nameof(WidthCm)),
            HeightCm = Read(HeightCm, nameof(HeightCm)),
            PackagingUnit = Read(PackagingUnit, nameof(PackagingUnit)),
            Manufacturer = Manufacturer,
            ManufacturerNumber = ManufacturerNumber,
            CustomsTariff = CustomsTariff,
            CountryOfOrigin = CountryOfOrigin,
            Tags = (Tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Remarks = Remarks,
            CustomPost = posted,
        };
        return ok ? input : null;
    }

    private async Task<IActionResult> AgainAsync(IReadOnlyDictionary<string, string[]> posted, CancellationToken ct)
    {
        string? json = null;
        if (Id is { } id && await items.GetAsync(id, ct) is { } item)
        {
            json = item.CustomFields?.GetRawText();
        }

        await LoadAsync(Unit, ct);
        var errors = ModelState.Where(e => e.Key.StartsWith(CustomFieldForm.Prefix, StringComparison.Ordinal) && e.Value is { Errors.Count: > 0 })
            .ToDictionary(e => e.Key[CustomFieldForm.Prefix.Length..], e => new CustomFieldError(e.Value!.Errors[0].ErrorMessage, []), StringComparer.Ordinal);
        Custom = await customFields.FormAsync(ItemsModule.ItemType, json, posted, errors, ct);
        return Page();
    }

    private void Fill(ItemDto item)
    {
        (Revision, Shown, Kind, Number, Name, Status) = (item.Revision, item.Name, item.Kind.ToString(), item.Number, item.Name, item.Status.ToString());
        (ShortDescription, Description, CategoryId, Unit) = (item.ShortDescription, item.Description, item.CategoryId?.ToString("D"), item.Unit);
        (SalesPrice, PriceMode, PurchasePrice, RateClass, TracksStock) =
            (ItemView.PriceField(item.SalesPrice), item.PriceMode.ToString(), ItemView.PriceField(item.PurchasePrice), item.RateClass, item.TracksStock || item.Kind == ItemKind.Service);
        (Gtin, WeightKg, LengthCm, WidthCm, HeightCm, PackagingUnit) =
            (item.Gtin, ItemView.Field(item.WeightKg), ItemView.Field(item.LengthCm), ItemView.Field(item.WidthCm), ItemView.Field(item.HeightCm), ItemView.Field(item.PackagingUnit));
        (Manufacturer, ManufacturerNumber, CustomsTariff, CountryOfOrigin, Tags, Remarks) =
            (item.Manufacturer, item.ManufacturerNumber, item.CustomsTariff, item.CountryOfOrigin, string.Join(", ", item.Tags), item.Remarks);
    }

    private async Task LoadAsync(string? currentUnit, CancellationToken ct)
    {
        Units = [.. (await items.UnitsAsync(ct)).Where(u => u.Active || u.Key == currentUnit).Select(u => new Choice(u.Key, u.Label))];
        var classes = new List<Choice>();
        foreach (var rateClass in await items.RateClassesAsync(ct))
        {
            classes.Add(new Choice(rateClass, ItemView.RateClass(rateClass, await items.RateClassNameAsync(rateClass, ct))));
        }

        RateClasses = classes;
        Categories = [new Choice(string.Empty, Text.T("items.Field.NoCategory")), .. (await categories.TreeAsync(ct)).Select(c => new Choice(c.Id.ToString("D"), new string('\u00a0', c.Depth * 2) + c.Name))];
        if (Id is null)
        {
            try
            {
                NextNumber = await items.PeekNumberAsync(Enum.TryParse<ItemKind>(Kind, out var kind) ? kind : ItemKind.Goods, ct);
            }
            catch (BizException)
            {
                NextNumber = null;
            }
        }
    }
}
