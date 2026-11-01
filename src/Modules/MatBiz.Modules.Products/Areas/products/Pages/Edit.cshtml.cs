using System.ComponentModel.DataAnnotations;
using System.Globalization;
using MatBiz.Modules.Products.Data;
using MatBiz.Modules.Products.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Products.Pages;

/// <summary>Creates and changes an article. GTIN and weight appear only for goods; purchase price and margin only with the right to them.</summary>
[RequirePermission(ProductsModule.Permissions.Write)]
public sealed class EditModel(ProductService products, IPlatformContext platform, ICustomFields customFields, ILookups lookups) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Art")]
        public ProductKind Kind { get; set; } = ProductKind.Goods;

        [Display(Name = "Status")]
        public ProductStatus Status { get; set; } = ProductStatus.Active;

        [Display(Name = "Name")]
        public string Name { get; set; } = "";

        [Display(Name = "Beschreibung")]
        public string? Description { get; set; }

        [Display(Name = "Kategorie")]
        public long? CategoryId { get; set; }

        [Display(Name = "Einheit")]
        public string? Unit { get; set; }

        [Display(Name = "Verkaufspreis netto")]
        public decimal? SalesPrice { get; set; }

        [Display(Name = "Einkaufspreis netto")]
        public decimal? PurchasePrice { get; set; }

        [Display(Name = "Steuersatz")]
        public decimal? VatRate { get; set; }

        [Display(Name = "EAN/GTIN")]
        public string? Gtin { get; set; }

        [Display(Name = "Gewicht (kg)")]
        public decimal? WeightKg { get; set; }

        [Display(Name = "Schlagwörter")]
        public string? Tags { get; set; }

        [Display(Name = "Bemerkungen")]
        public string? Remarks { get; set; }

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

        public ProductInput ToInput() => new()
        {
            Kind = Kind,
            Status = Status,
            Name = Name,
            Description = Description,
            CategoryId = CategoryId,
            Unit = Unit,
            SalesPrice = SalesPrice,
            PurchasePrice = PurchasePrice,
            VatRate = VatRate,
            Gtin = Gtin,
            WeightKg = WeightKg,
            Tags = (Tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Remarks = Remarks,
            ShortDescription = ShortDescription,
            Manufacturer = Manufacturer,
            ManufacturerNumber = ManufacturerNumber,
            LengthCm = LengthCm,
            WidthCm = WidthCm,
            HeightCm = HeightCm,
            PackagingUnit = PackagingUnit,
            CustomsTariff = CustomsTariff,
            CountryOfOrigin = CountryOfOrigin,
            Condition = Condition,
            ConditionNote = ConditionNote,
            SerialNumber = SerialNumber,
            IsUnique = IsUnique,
            MarginScheme = MarginScheme,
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
                SerialNumber = p.SerialNumber, IsUnique = p.IsUnique, MarginScheme = p.MarginScheme,
            };
        }
        else
        {
            Input.VatRate = products.DefaultVatRate;
            Input.Unit = (await products.UnitsAsync(HttpContext.RequestAborted)).FirstOrDefault();
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var posted = CustomFieldPost.Read(Request.Form);
        var input = Input.ToInput() with { CustomPost = posted };
        var result = Id is { } id
            ? await products.UpdateAsync(id, input, HttpContext.RequestAborted)
            : await products.CreateAsync(input, HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.Length == 0 ? string.Empty : field.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal) ? field : "Input." + field, message);
            }

            Product = Id is null ? null : await products.FindAsync(Id.Value);
            await PrepareAsync(posted, result.Errors.Where(e => e.Key.StartsWith(CustomFieldPost.Prefix, StringComparison.Ordinal))
                .ToDictionary(e => e.Key[CustomFieldPost.Prefix.Length..], e => e.Value));
            return Page();
        }

        Flash(Id is null ? $"{result.Value!.Name} ist angelegt ({result.Value.Number})." : $"{result.Value!.Name} ist gespeichert.");
        return Redirect($"/products/Details?id={result.Value.Id}");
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

    private async Task PrepareAsync(IReadOnlyDictionary<string, string[]>? posted = null, IReadOnlyDictionary<string, string>? customErrors = null)
    {
        CustomForm = await customFields.FormAsync(ProductsModule.Records.Product, Product?.CustomValues, posted, customErrors, HttpContext.RequestAborted);
        var title = Product is null ? "Neuer Artikel" : Product.Name;
        Head(title, Product?.Number ?? "Die Artikelnummer wird beim Speichern vergeben.", ("Artikel & Lager", null), ("Artikel", "/products"), (title, null));
        Categories = [.. ProductService.Tree(await products.CategoriesAsync(HttpContext.RequestAborted))
            .Select(t => new SelectListItem(string.Concat(Enumerable.Repeat("– ", t.Depth)) + t.Category.Name, t.Category.Id.ToString(CultureInfo.InvariantCulture)))];

        // A unit that was removed from the settings stays selectable for the articles that still have it.
        var units = (await products.UnitsAsync(HttpContext.RequestAborted)).ToList();
        if (Input.Unit is { Length: > 0 } current && !units.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            units.Add(current);
        }

        Units = [.. units.Select(u => new SelectListItem(u, u))];
        Conditions = [.. (await lookups.ValuesAsync(ProductsModule.Lists.Condition, false, HttpContext.RequestAborted))
            .Where(v => v.Active || v.Key == Input.Condition).Select(v => new SelectListItem(v.Label, v.Key))];
    }
}
