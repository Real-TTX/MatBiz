using MatBiz.Contracts;
using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Items.Pages;

/// <summary>
/// The page of an item with its tabs: overview, prices, pictures, variants, and the tabs other modules add (stock, purchasing …). Pictures are
/// added, put in order and removed here; the attributes of variants are set here and the variants made.
/// </summary>
[RequireRight(ItemsModule.Read)]
public sealed class DetailsModel(
    ItemService items,
    ItemPriceService prices,
    ItemImageService images,
    VariantService variants,
    ICustomFields customFields,
    AuditTrail audit,
    IRecordContributions contributions) : UiPageModel
{
    public const string Overview = "overview";
    public const string Prices = "prices";
    public const string Images = "images";
    public const string Variants = "variants";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The tab shown.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    public ItemDto Item { get; private set; } = null!;

    /// <summary>The name of the rate class of the item in the country of the company (X-04).</summary>
    public string RateClassName { get; private set; } = string.Empty;

    /// <summary>The main item of a variant.</summary>
    public ItemDto? Parent { get; private set; }

    public RecordTabsModel? Tabs { get; private set; }

    public IReadOnlyList<RecordActionDto> Actions { get; private set; } = [];

    public IReadOnlyList<ItemPriceDto> PriceList { get; private set; } = [];

    public IReadOnlyList<ItemImageDto> ImageList { get; private set; } = [];

    public IReadOnlyList<ItemListItem> VariantList { get; private set; } = [];

    public IReadOnlyList<CustomFieldDisplayDto> CustomValues { get; private set; } = [];

    public PageResult<AuditEntryDto>? History { get; private set; }

    /// <summary>The attributes as the form shows them: up to three rows of a name and its values joined by a comma.</summary>
    public IReadOnlyList<(string Name, string Values)> OptionRows { get; private set; } = [];

    public bool CanWrite => items.CanWrite;

    public bool SeesPurchasePrices => items.SeesPurchasePrices;

    public bool HasPriceGroups => items.HasPriceGroups;

    public string Active => Tab is Prices or Images or Variants ? Tab : Overview;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ? Page() : NotFound();

    /// <summary>Adds a picture (the field <c>File</c>, the text <c>AltText</c>).</summary>
    public async Task<IActionResult> OnPostUploadAsync(IFormFile? file, string? altText, CancellationToken ct)
    {
        Tab = Images;
        return await RunAsync(
            async () =>
            {
                if (file is null)
                {
                    await images.AddAsync(Id, new FileUpload(string.Empty, 0, Stream.Null), altText, ct);
                    return;
                }

                await using var stream = file.OpenReadStream();
                await images.AddAsync(Id, new FileUpload(file.FileName, file.Length, stream), altText, ct);
            },
            "items.Image.Added",
            ct);
    }

    /// <summary>Moves a picture to the front: it becomes the main picture.</summary>
    public async Task<IActionResult> OnPostMainAsync(Guid image, CancellationToken ct)
    {
        Tab = Images;
        return await RunAsync(() => images.ReorderAsync(Id, [image], ct), "items.Image.Main", ct);
    }

    /// <summary>Moves a picture one place to the front.</summary>
    public async Task<IActionResult> OnPostForwardAsync(Guid image, CancellationToken ct)
    {
        Tab = Images;
        var order = (await images.ListAsync(Id, ct)).Select(i => i.Id).ToList();
        var at = order.IndexOf(image);
        if (at > 0)
        {
            (order[at - 1], order[at]) = (order[at], order[at - 1]);
        }

        return await RunAsync(() => images.ReorderAsync(Id, order, ct), "items.Image.Moved", ct);
    }

    public async Task<IActionResult> OnPostRemoveImageAsync(Guid image, CancellationToken ct)
    {
        Tab = Images;
        if ((await images.ListAsync(Id, ct)).All(i => i.Id != image))
        {
            return NotFound();
        }

        return await RunAsync(() => images.RemoveAsync(image, ct), "items.Image.Removed", ct);
    }

    public async Task<IActionResult> OnPostRemovePriceAsync(Guid price, CancellationToken ct)
    {
        Tab = Prices;
        if ((await prices.ListAsync(Id, ct)).All(p => p.Id != price))
        {
            return NotFound();
        }

        return await RunAsync(() => prices.RemoveAsync(price, ct), "items.Price.Removed", ct);
    }

    /// <summary>Sets the attributes of the variants (<c>OptionName</c>/<c>OptionValues</c>, up to three rows).</summary>
    public async Task<IActionResult> OnPostOptionsAsync(string[]? optionName, string[]? optionValues, CancellationToken ct)
    {
        Tab = Variants;
        var names = optionName ?? [];
        var values = optionValues ?? [];
        var options = names.Select((name, i) => new VariantOption(
            name ?? string.Empty,
            [.. (i < values.Length ? values[i] ?? string.Empty : string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)])).ToList();
        return await RunAsync(() => variants.SetOptionsAsync(Id, new VariantOptionsInput(options), ct), "items.Variants.OptionsSaved", ct);
    }

    public async Task<IActionResult> OnPostGenerateAsync(CancellationToken ct)
    {
        Tab = Variants;
        IReadOnlyList<ItemDto> made = [];
        var result = await RunAsync(async () => made = await variants.GenerateAsync(Id, ct), null, ct);
        if (result is RedirectResult)
        {
            Flash(Text.T("items.Variants.Made", made.Count));
        }

        return result;
    }

    /// <summary>Runs a change; afterwards back to the tab with <paramref name="done"/>, or the page again with the error.</summary>
    private async Task<IActionResult> RunAsync(Func<Task> change, string? done, CancellationToken ct)
    {
        try
        {
            await change();
        }
        catch (BizException ex)
        {
            AddError(ex.Field is "file" ? "File" : null, Text.T(ex.TextKey, [.. ex.Args]));
            return await LoadAsync(ct) ? Page() : NotFound();
        }

        if (done is not null)
        {
            Flash(Text.T(done));
        }

        return Redirect($"/items/Details?id={Id}&tab={Tab}");
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await items.GetAsync(Id, ct) is not { } item)
        {
            return false;
        }

        Item = item;
        RateClassName = ItemView.RateClass(item.RateClass, await items.RateClassNameAsync(item.RateClass, ct));
        Parent = item.ParentId is { } parent ? await items.GetAsync(parent, ct) : null;
        var record = new RecordRef(ItemsModule.ItemType, Id);
        Actions = await contributions.ActionsAsync(record, ct);
        var href = "/items/Details?id=" + Id + "&tab=";
        ImageList = await images.ListAsync(Id, ct);
        PriceList = await prices.ListAsync(Id, ct);
        VariantList = item.ParentId is null ? await variants.ListAsync(Id, ct) : [];
        RecordTabDto[] own =
        [
            new("items." + Overview, Text.T("items.Tab.Overview"), "tag", href + Overview),
            new("items." + Prices, Text.T("items.Tab.Prices"), "currency", href + Prices) { Count = PriceList.Count },
            new("items." + Images, Text.T("items.Tab.Images"), "image", href + Images) { Count = ImageList.Count },
            .. item.ParentId is null ? [new RecordTabDto("items." + Variants, Text.T("items.Tab.Variants"), "layers", href + Variants) { Count = VariantList.Count }] : Array.Empty<RecordTabDto>(),
        ];
        Tabs = await RecordView.TabsAsync(contributions, record, own, "items." + Active, ct);
        if (Active == Overview)
        {
            CustomValues = await customFields.DisplayAsync(ItemsModule.ItemType, item.CustomFields?.GetRawText(), ct);
            History = await audit.HistoryAsync(record, ct: ct);
        }

        var rows = item.VariantOptions.Select(o => (o.Name, string.Join(", ", o.Values))).ToList();
        while (rows.Count < VariantService.MaxOptions)
        {
            rows.Add((string.Empty, string.Empty));
        }

        OptionRows = rows;
        return true;
    }
}
