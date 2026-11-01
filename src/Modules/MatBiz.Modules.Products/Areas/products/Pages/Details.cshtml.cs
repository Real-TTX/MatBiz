using MatBiz.Modules.Products.Data;
using MatBiz.Modules.Products.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Products.Pages;

/// <summary>An article: master data, prices (the purchase price and the margin only with the right to them), logistics for goods.</summary>
[RequirePermission(ProductsModule.Permissions.Read)]
public sealed class DetailsModel(ProductService products, VariantService variants, PricingService pricing, RelationService relations, AttachmentService attachments, IPlatformContext platform, IUserDirectory users,
    ICustomFields customFields, ILookups lookups, IEnumerable<IProductChannels> channelSources) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    public Product Product { get; private set; } = null!;

    public IReadOnlyList<CustomFieldDisplay> CustomValues { get; private set; } = [];

    public List<Product> Variants { get; private set; } = [];

    public List<ProductRelation> Relations { get; private set; } = [];

    public List<ProductAttachment> Attachments { get; private set; } = [];

    public List<ProductRelation> UsedBy { get; private set; } = [];

    public List<Microsoft.AspNetCore.Mvc.Rendering.SelectListItem> RelationKinds { get; } = MatBiz.Sdk.Ui.Options.Of<RelationKind>(Labels.Of);

    public IReadOnlyList<LookupValue> Groups { get; private set; } = [];

    /// <summary>The sales channels of the article (empty when the module "channels" is off).</summary>
    public IReadOnlyList<ProductChannel> Channels { get; private set; } = [];

    public bool HasChannels => channelSources.Any();

    /// <summary>The label of the condition of the article (its key when the value list no longer has it).</summary>
    public string? ConditionLabel { get; private set; }

    public string GroupLabel(string? key) => key is null ? "alle Kunden" : Groups.FirstOrDefault(g => g.Key == key)?.Label ?? key;

    public IReadOnlyList<VariantOption> Options { get; private set; } = [];

    /// <summary>The main article of a variant.</summary>
    public Product? Parent { get; private set; }

    /// <summary>The attributes as the form shows them: one line per attribute, "Größe: S, M, L".</summary>
    [BindProperty]
    public string? OptionsText { get; set; }

    public string? Error { get; private set; }

    /// <summary>The long description as safe HTML (simple formatting only).</summary>
    public Microsoft.AspNetCore.Html.HtmlString DescriptionHtml => new(ProductText.ToHtml(Product.Description));

    public IReadOnlyDictionary<long, string> Names { get; private set; } = new Dictionary<long, string>();

    public bool CanWrite => platform.Has(ProductsModule.Permissions.Write);

    public bool CanShare => platform.Has(PlatformPermissions.Share);

    public bool SeesPurchasePrices => products.SeesPurchasePrices;

    public string Currency => products.Currency;

    public string ShareUrl => $"/Shares/Create?type={ProductShare.Type}&id={Id}&returnUrl={Uri.EscapeDataString($"/products/Details?id={Id}")}";

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostImageAsync(IFormFile? image, string? altText)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        if (image is null || image.Length == 0)
        {
            Error = "Bitte wähle ein Bild aus.";
            return await LoadAsync() ? Page() : NotFound();
        }

        await using var content = image.OpenReadStream();
        var result = await products.AddImageAsync(Id, content, image.FileName, altText, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            Error = result.Errors.Values.First();
            return await LoadAsync() ? Page() : NotFound();
        }

        Flash("Das Bild ist hochgeladen.");
        return Redirect($"/products/Details?id={Id}#images");
    }

    public async Task<IActionResult> OnPostPriceAsync(decimal? minQuantity, decimal? price, string? customerGroup, DateOnly? validFrom, DateOnly? validTo)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var result = price is { } amount
            ? await pricing.AddAsync(Id, new ProductPriceInput(minQuantity, amount, customerGroup, validFrom, validTo), HttpContext.RequestAborted)
            : ChangeResult<ProductPrice>.Fail("Price", "Bitte gib einen Preis ein.");
        if (!result.Succeeded)
        {
            Error = result.Errors.Values.First();
            return await LoadAsync() ? Page() : NotFound();
        }

        Flash("Der Preis ist gespeichert.");
        return Redirect($"/products/Details?id={Id}#prices");
    }

    public async Task<IActionResult> OnPostRelationAsync(long? relatedId, RelationKind relationKind)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var result = await relations.AddAsync(Id, new RelationInput(relatedId ?? 0, relationKind), HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            Error = result.Errors.Values.First();
            return await LoadAsync() ? Page() : NotFound();
        }

        return Redirect($"/products/Details?id={Id}#relations");
    }

    public async Task<IActionResult> OnPostAttachmentAsync(IFormFile? file, string? title)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        if (file is null || file.Length == 0)
        {
            Error = "Bitte wähle eine PDF-Datei aus.";
            return await LoadAsync() ? Page() : NotFound();
        }

        await using var content = file.OpenReadStream();
        var result = await attachments.AddAsync(Id, content, file.FileName, title, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            Error = result.Errors.Values.First();
            return await LoadAsync() ? Page() : NotFound();
        }

        Flash("Der Anhang ist hochgeladen.");
        return Redirect($"/products/Details?id={Id}#attachments");
    }

    public async Task<IActionResult> OnPostRemoveAttachmentAsync(long attachmentId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        await attachments.RemoveAsync(Id, attachmentId, HttpContext.RequestAborted);
        return Redirect($"/products/Details?id={Id}#attachments");
    }

    public async Task<IActionResult> OnPostRemoveRelationAsync(long relationId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        await relations.RemoveAsync(Id, relationId, HttpContext.RequestAborted);
        return Redirect($"/products/Details?id={Id}#relations");
    }

    public async Task<IActionResult> OnPostRemovePriceAsync(long priceId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        await pricing.RemoveAsync(Id, priceId, HttpContext.RequestAborted);
        return Redirect($"/products/Details?id={Id}#prices");
    }

    public async Task<IActionResult> OnPostVariantOptionsAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var options = (OptionsText ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(':', 2))
            .Select(parts => new VariantOption(parts[0].Trim(), parts.Length < 2 ? [] : [.. parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]))
            .ToList();
        if (await variants.SetOptionsAsync(Id, options, HttpContext.RequestAborted) is { } error)
        {
            Error = error;
            return await LoadAsync() ? Page() : NotFound();
        }

        Flash("Die Merkmale sind gespeichert.");
        return Redirect($"/products/Details?id={Id}#variants");
    }

    public async Task<IActionResult> OnPostGenerateVariantsAsync()
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        var (created, error) = await variants.GenerateAsync(Id, HttpContext.RequestAborted);
        if (error is not null)
        {
            Error = error;
            return await LoadAsync() ? Page() : NotFound();
        }

        Flash(created == 0 ? "Alle Varianten gibt es schon." : $"{Ui.Plural(created, "Variante", "Varianten")} angelegt.");
        return Redirect($"/products/Details?id={Id}#variants");
    }

    public async Task<IActionResult> OnPostMainImageAsync(long imageId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        await products.SetMainImageAsync(Id, imageId, HttpContext.RequestAborted);
        return Redirect($"/products/Details?id={Id}#images");
    }

    public async Task<IActionResult> OnPostRemoveImageAsync(long imageId)
    {
        if (!CanWrite)
        {
            return Forbid();
        }

        await products.RemoveImageAsync(Id, imageId, HttpContext.RequestAborted);
        Flash("Das Bild ist entfernt.");
        return Redirect($"/products/Details?id={Id}#images");
    }

    private async Task<bool> LoadAsync()
    {
        var product = await products.FindAsync(Id, HttpContext.RequestAborted);
        if (product is null)
        {
            return false;
        }

        Product = product;
        CustomValues = await customFields.DisplayAsync(ProductsModule.Records.Product, product.CustomValues, HttpContext.RequestAborted);
        Groups = await lookups.ValuesAsync(PricingService.GroupList, true, HttpContext.RequestAborted);
        if (channelSources.FirstOrDefault() is { } source)
        {
            Channels = await source.OfAsync(product.Id, HttpContext.RequestAborted);
        }

        ConditionLabel = product.Condition is { } condition
            ? (await lookups.ValuesAsync(ProductsModule.Lists.Condition, true, HttpContext.RequestAborted)).FirstOrDefault(v => v.Key == condition)?.Label ?? condition
            : null;
        Relations = await relations.OfAsync(product.Id, HttpContext.RequestAborted);
        Attachments = await attachments.OfAsync(product.Id, HttpContext.RequestAborted);
        UsedBy = await relations.UsedByAsync(product.Id, HttpContext.RequestAborted);
        if (product.ParentId is { } parentId)
        {
            Parent = await products.FindAsync(parentId, HttpContext.RequestAborted);
            Options = Parent is null ? [] : VariantService.OptionsOf(Parent);
        }
        else
        {
            Options = VariantService.OptionsOf(product);
            Variants = await variants.VariantsAsync(product.Id, HttpContext.RequestAborted);
            OptionsText ??= string.Join("\n", Options.Select(o => $"{o.Name}: {string.Join(", ", o.Values)}"));
        }
        Names = await users.NamesAsync(new[] { product.CreateUserId, product.UpdateUserId }.OfType<long>());
        ViewData["OwnHead"] = true;
        Head(product.Name, product.Number, ("Artikel & Lager", null), ("Artikel", "/products"), (product.Name, null));
        return true;
    }

    public string Money(decimal? amount) => amount is { } value ? Fmt.Money(value, Currency) : "–";
}
