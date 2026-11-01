using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Products.Data;
using MatBiz.Modules.Products.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Products.Pages;

/// <summary>
/// Creates and changes an article on one page, the way a shop back office does: text, pictures, prices, stock data, shipping and search engine data
/// in the main column; status, sales channels, organisation and condition at the side. "Speichern und veröffentlichen" also puts the article on the
/// checked channels (when the module "channels" is on). GTIN, weight and the retail fields only for goods; purchase price only with the right to it.
/// </summary>
[RequirePermission(ProductsModule.Permissions.Write)]
public sealed class EditModel(ProductService products, IPlatformContext platform, ICustomFields customFields, ILookups lookups, IEnumerable<IProductChannels> channelSources,
    IEnumerable<IProductStock> stockSources, VariantService variantService)
    : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Art")] public ProductKind Kind { get; set; } = ProductKind.Goods;
        [Display(Name = "Status")] public ProductStatus Status { get; set; } = ProductStatus.Active;
        [Display(Name = "Titel")] public string Name { get; set; } = "";
        [Display(Name = "Beschreibung")] public string? Description { get; set; }
        [Display(Name = "Kategorie")] public long? CategoryId { get; set; }
        [Display(Name = "Einheit")] public string? Unit { get; set; }
        [Display(Name = "Verkaufspreis netto")] public decimal? SalesPrice { get; set; }
        [Display(Name = "Einkaufspreis netto")] public decimal? PurchasePrice { get; set; }
        [Display(Name = "Steuersatz")] public decimal? VatRate { get; set; }
        [Display(Name = "EAN/GTIN")] public string? Gtin { get; set; }
        [Display(Name = "Gewicht (kg)")] public decimal? WeightKg { get; set; }
        [Display(Name = "Schlagwörter")] public string? Tags { get; set; }
        [Display(Name = "Bemerkungen")] public string? Remarks { get; set; }
        [Display(Name = "Kurztext")] public string? ShortDescription { get; set; }
        [Display(Name = "Hersteller")] public string? Manufacturer { get; set; }
        [Display(Name = "Herstellernummer")] public string? ManufacturerNumber { get; set; }
        [Display(Name = "Länge (cm)")] public decimal? LengthCm { get; set; }
        [Display(Name = "Breite (cm)")] public decimal? WidthCm { get; set; }
        [Display(Name = "Höhe (cm)")] public decimal? HeightCm { get; set; }
        [Display(Name = "Verpackungseinheit")] public decimal? PackagingUnit { get; set; }
        [Display(Name = "Zolltarifnummer")] public string? CustomsTariff { get; set; }
        [Display(Name = "Ursprungsland")] public string? CountryOfOrigin { get; set; }
        [Display(Name = "Zustand")] public string? Condition { get; set; }
        [Display(Name = "Zustandsbeschreibung")] public string? ConditionNote { get; set; }
        [Display(Name = "Seriennummer")] public string? SerialNumber { get; set; }
        [Display(Name = "Einzelstück")] public bool IsUnique { get; set; }
        [Display(Name = "Differenzbesteuerung (§ 25a UStG)")] public bool MarginScheme { get; set; }
        [Display(Name = "Streichpreis netto")] public decimal? CompareAtPrice { get; set; }
        [Display(Name = "Adresse im Shop")] public string? Handle { get; set; }
        [Display(Name = "Titel für Suchmaschinen")] public string? SeoTitle { get; set; }
        [Display(Name = "Beschreibung für Suchmaschinen")] public string? SeoDescription { get; set; }

        public ProductInput ToInput() => new()
        {
            Kind = Kind, Status = Status, Name = Name, Description = Description, CategoryId = CategoryId, Unit = Unit, SalesPrice = SalesPrice,
            PurchasePrice = PurchasePrice, VatRate = VatRate, Gtin = Gtin, WeightKg = WeightKg,
            Tags = (Tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Remarks = Remarks, ShortDescription = ShortDescription, Manufacturer = Manufacturer, ManufacturerNumber = ManufacturerNumber, LengthCm = LengthCm,
            WidthCm = WidthCm, HeightCm = HeightCm, PackagingUnit = PackagingUnit, CustomsTariff = CustomsTariff, CountryOfOrigin = CountryOfOrigin,
            Condition = Condition, ConditionNote = ConditionNote, SerialNumber = SerialNumber, IsUnique = IsUnique, MarginScheme = MarginScheme,
            CompareAtPrice = CompareAtPrice, Handle = Handle, SeoTitle = SeoTitle, SeoDescription = SeoDescription,
        };
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public Product? Product { get; private set; }

    public bool CanDelete => platform.Has(ProductsModule.Permissions.Delete);

    public bool SeesPurchasePrices => products.SeesPurchasePrices;

    public string Currency => products.Currency;

    public List<SelectListItem> Kinds { get; } = Options.Of<ProductKind>(Labels.Of);

    public List<SelectListItem> Statuses { get; } = Options.Of<ProductStatus>(Labels.Of);

    public List<SelectListItem> Units { get; private set; } = [];

    public List<SelectListItem> VatRates { get; } =
        [.. ProductService.VatRates.Select(r => new SelectListItem(Labels.Vat(r), r.ToString(CultureInfo.InvariantCulture)))];

    public List<SelectListItem> Categories { get; private set; } = [];

    public List<SelectListItem> Conditions { get; private set; } = [];

    public CustomFieldForm CustomForm { get; private set; } = new(ProductsModule.Records.Product, []);

    /// <summary>The sales channels (empty when the module "channels" is off).</summary>
    public IReadOnlyList<ProductChannel> Channels { get; private set; } = [];

    public bool HasChannels => channelSources.Any();

    /// <summary>The stock of the article (null: the module "stock" is off, or it does not know the article yet).</summary>
    public ProductStockLevel? Stock { get; private set; }

    public bool HasStock => stockSources.Any();

    public bool CanBookStock => stockSources.FirstOrDefault()?.CanBook ?? false;

    /// <summary>The attributes of the variants, one per line: "Größe: S, M, L".</summary>
    [BindProperty]
    public string? VariantOptionsText { get; set; }

    /// <summary>The variants of a main article, with their stock.</summary>
    public List<(Product Variant, string Label, ProductStockLevel? Stock)> Variants { get; private set; } = [];

    public bool IsVariant => Product?.ParentId is not null;

    /// <summary>The rows of the attribute editor: the attributes there are, and empty rows up to three.</summary>
    public List<(string Name, string Values)> OptionRows { get; private set; } = [];

    /// <summary>The posted choice of channels (kept when the page comes back with errors).</summary>
    public HashSet<string> CheckedChannels { get; private set; } = new(StringComparer.Ordinal);

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is not null)
        {
            Product = await products.FindAsync(Id.Value);
            if (Product is null)
            {
                return NotFound();
            }

            var p = Product;
            Input = new InputModel
            {
                Kind = p.Kind, Status = p.Status, Name = p.Name, Description = p.Description, CategoryId = p.CategoryId, Unit = p.Unit, SalesPrice = p.SalesPrice,
                PurchasePrice = SeesPurchasePrices ? p.PurchasePrice : null, VatRate = decimal.Round(p.VatRate, 0), Gtin = p.Gtin, WeightKg = p.WeightKg,
                Tags = string.Join(", ", p.Tags), Remarks = p.Remarks, ShortDescription = p.ShortDescription, Manufacturer = p.Manufacturer,
                ManufacturerNumber = p.ManufacturerNumber, LengthCm = p.LengthCm, WidthCm = p.WidthCm, HeightCm = p.HeightCm, PackagingUnit = p.PackagingUnit,
                CustomsTariff = p.CustomsTariff, CountryOfOrigin = p.CountryOfOrigin, Condition = p.Condition, ConditionNote = p.ConditionNote,
                SerialNumber = p.SerialNumber, IsUnique = p.IsUnique, MarginScheme = p.MarginScheme, CompareAtPrice = p.CompareAtPrice, Handle = p.Handle,
                SeoTitle = p.SeoTitle, SeoDescription = p.SeoDescription,
            };
        }
        else
        {
            Input.VatRate = products.DefaultVatRate;
            Input.Unit = (await products.UnitsAsync(HttpContext.RequestAborted)).FirstOrDefault();
        }

        await PrepareAsync();
        CheckedChannels = [.. Channels.Where(c => c.Selected).Select(c => c.Key)];
        return Page();
    }

    /// <summary>Saves the article, its pictures and its channels; with <paramref name="publish"/> the checked channels get it online.</summary>
    public async Task<IActionResult> OnPostAsync(bool publish, List<IFormFile>? images, long[]? removeImages, long[]? imageOrder, decimal? stockCount,
        string[]? optionName, string[]? optionValues)
    {
        // The attribute editor posts rows of name and values; as text they are "Name: Wert, Wert" per line.
        if (optionName is not null)
        {
            VariantOptionsText = string.Join("\n", optionName.Select((name, i) => (Name: name?.Trim() ?? "", Values: i < (optionValues?.Length ?? 0) ? optionValues![i]?.Trim() ?? "" : ""))
                .Where(o => o.Name.Length > 0 || o.Values.Length > 0).Select(o => $"{o.Name}: {o.Values}"));
        }

        var ct = HttpContext.RequestAborted;
        var posted = CustomFieldPost.Read(Request.Form);
        var input = Input.ToInput() with { CustomPost = posted };
        var result = Id is { } id ? await products.UpdateAsync(id, input, ct) : await products.CreateAsync(input, ct);
        if (!result.Succeeded)
        {
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.Length == 0 ? string.Empty : field.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal) ? field : "Input." + field, message);
            }

            Product = Id is null ? null : await products.FindAsync(Id.Value);
            await PrepareAsync(posted, result.Errors.Where(e => e.Key.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal))
                .ToDictionary(e => e.Key[CustomFieldPost.Prefix.Length..], e => e.Value));
            CheckedChannels = [.. ProductChannelPost.Checked(Request.Form)];
            if (images is { Count: > 0 })
            {
                ModelState.AddModelError(string.Empty, "Die gewählten Bilder bitte noch einmal auswählen (nach einem Fehler schickt der Browser sie nicht erneut).");
            }

            return Page();
        }

        var product = result.Value!;
        var notes = new List<string>();
        var infos = new List<string>();

        // Pictures: remove, put in the order of the list (the first is the main picture), add the new ones behind.
        foreach (var imageId in removeImages ?? [])
        {
            await products.RemoveImageAsync(product.Id, imageId, ct);
        }

        if (imageOrder is { Length: > 0 })
        {
            await products.SetImageOrderAsync(product.Id, [.. imageOrder.Where(i => !(removeImages ?? []).Contains(i))], ct);
        }

        foreach (var file in images ?? [])
        {
            if (file.Length == 0)
            {
                continue;
            }

            await using var content = file.OpenReadStream();
            var added = await products.AddImageAsync(product.Id, content, file.FileName, product.Name, ct);
            if (!added.Succeeded)
            {
                notes.Add($"{file.FileName}: {string.Join(" ", added.Errors.Values)}");
            }
        }

        // Variants: the attributes (and the variants that are missing for them), then price and EAN per variant from the table.
        if (product.ParentId is null && (VariantOptionsText ?? "").Replace("\r", "", StringComparison.Ordinal).Trim() != OptionsText(product))
        {
            var options = (VariantOptionsText ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split(':', 2))
                .Select(parts => new VariantOption(parts[0].Trim(), parts.Length < 2 ? [] : [.. parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]))
                .ToList();
            if (await variantService.SetOptionsAsync(product.Id, options, ct) is { } optionError)
            {
                notes.Add("Varianten: " + optionError);
            }
            else if (options.Count > 0)
            {
                var (created, generateError) = await variantService.GenerateAsync(product.Id, ct);
                if (generateError is not null)
                {
                    notes.Add("Varianten: " + generateError);
                }
                else if (created > 0)
                {
                    infos.Add($"{Ui.Plural(created, "Variante", "Varianten")} angelegt.");
                }
            }
        }

        var stock = stockSources.FirstOrDefault();
        foreach (var key in Request.Form.Keys.Where(k => k.StartsWith("variantPrice.", StringComparison.Ordinal)))
        {
            if (!long.TryParse(key["variantPrice.".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var variantId))
            {
                continue;
            }

            var price = Number(Request.Form[key]);
            if (await products.SetVariantFieldsAsync(variantId, price, Request.Form[$"variantGtin.{variantId}"], ct) is { } variantError)
            {
                notes.Add(variantError);
            }

            if (stock is { CanBook: true } && Number(Request.Form[$"variantStock.{variantId}"]) is { } variantCount
                && Number(Request.Form[$"variantStockWas.{variantId}"]) != variantCount
                && await stock.CountAsync(variantId, variantCount, "Bestand am Hauptartikel gesetzt", ct) is { } countError)
            {
                notes.Add(countError);
            }
        }

        // Stock: a changed quantity of the default warehouse is a count (an inventory booking).
        if (stock is { CanBook: true } && product.Kind == ProductKind.Goods && stockCount is { } counted
            && Number(Request.Form["stockCountWas"]) != counted && await stock.CountAsync(product.Id, counted, null, ct) is { } stockError)
        {
            notes.Add("Bestand: " + stockError);
        }

        // Channels: a check per channel shown on the page (a hidden field names each, so that an unchecked one counts as well).
        var published = 0;
        if (channelSources.FirstOrDefault() is { } source)
        {
            var choices = ProductChannelPost.Read(Request.Form);
            var problems = await source.SaveAsync(product.Id, choices, publish, ct);
            notes.AddRange(problems.Select(p => $"{p.Key}: {p.Value}"));
            published = publish ? choices.Count(c => c.Selected && !problems.ContainsKey(c.Key)) : 0;
        }

        var saved = Id is null ? $"{product.Name} ist angelegt ({product.Number})" : $"{product.Name} ist gespeichert";
        Flash((published > 0 ? $"{saved} und wird auf {Ui.Plural(published, "Kanal", "Kanälen")} veröffentlicht." : saved + ".") + (infos.Count > 0 ? " " + string.Join(" ", infos) : ""));
        if (notes.Count > 0)
        {
            FlashError(string.Join(" ", notes));
        }

        return Redirect($"/products/Details?id={product.Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (!CanDelete)
        {
            return Forbid();
        }

        if (Id is { } id && await products.DeleteAsync(id, HttpContext.RequestAborted))
        {
            Flash("Der Artikel ist gelöscht.");
        }

        return Redirect("/products");
    }

    private void FillOptionRows()
    {
        while (OptionRows.Count < 3)
        {
            OptionRows.Add(("", ""));
        }
    }

    private static decimal? Number(string? text)
        => decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v
            : decimal.TryParse(text, NumberStyles.Number, CultureInfo.GetCultureInfo("de-DE"), out var de) ? de : null;

    /// <summary>The attributes of a main article as text, one per line ("Größe: S, M, L").</summary>
    public static string OptionsText(Product p) => string.Join("\n", VariantService.OptionsOf(p).Select(o => $"{o.Name}: {string.Join(", ", o.Values)}"));

    private async Task PrepareAsync(IReadOnlyDictionary<string, string[]>? posted = null, IReadOnlyDictionary<string, string>? customErrors = null)
    {
        var ct = HttpContext.RequestAborted;
        CustomForm = await customFields.FormAsync(ProductsModule.Records.Product, Product?.CustomValues, posted, customErrors, ct);
        var title = Product is null ? "Neuer Artikel" : Product.Name;
        Head(title, Product?.Number ?? "Die Artikelnummer wird beim Speichern vergeben.", ("Artikel & Lager", null), ("Artikel", "/products"), (title, null));
        Categories = [.. ProductService.Tree(await products.CategoriesAsync(ct))
            .Select(t => new SelectListItem(string.Concat(Enumerable.Repeat("– ", t.Depth)) + t.Category.Name, t.Category.Id.ToString(CultureInfo.InvariantCulture)))];

        // A unit that was removed from the settings stays selectable for the articles that still have it.
        var units = (await products.UnitsAsync(ct)).ToList();
        if (Input.Unit is { Length: > 0 } current && !units.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            units.Add(current);
        }

        Units = [.. units.Select(u => new SelectListItem(u, u))];
        Conditions = [.. (await lookups.ValuesAsync(ProductsModule.Lists.Condition, false, ct))
            .Where(v => v.Active || v.Key == Input.Condition).Select(v => new SelectListItem(v.Label, v.Key))];
        if (channelSources.FirstOrDefault() is { } source)
        {
            Channels = await source.OfAsync(Product?.Id ?? 0, ct);
        }

        OptionRows = [.. (VariantOptionsText ?? "").Replace("\r", "", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(':', 2)).Select(parts => (parts[0].Trim(), parts.Length < 2 ? "" : parts[1].Trim()))];
        var stock = stockSources.FirstOrDefault();
        if (Product is { } p)
        {
            Stock = stock is null ? null : await stock.OfAsync(p.Id, ct);
            VariantOptionsText ??= OptionsText(p);
            if (OptionRows.Count == 0)
            {
                OptionRows = [.. VariantService.OptionsOf(p).Select(o => (o.Name, string.Join(", ", o.Values)))];
            }
            if (p.ParentId is null)
            {
                var options = VariantService.OptionsOf(p);
                foreach (var v in await variantService.VariantsAsync(p.Id, ct))
                {
                    Variants.Add((v, VariantService.Label(VariantService.ValuesOf(v), options), stock is null ? null : await stock.OfAsync(v.Id, ct)));
                }
            }
        }

        FillOptionRows();
    }
}
