using MatBiz.Modules.Products.Data;
using MatBiz.Modules.Products.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Modules.Products.Pages;

/// <summary>An article: master data, prices (the purchase price and the margin only with the right to them), logistics for goods.</summary>
[RequirePermission(ProductsModule.Permissions.Read)]
public sealed class DetailsModel(ProductService products, IPlatformContext platform, IUserDirectory users) : PageModelBase
{
    [BindProperty(SupportsGet = true)]
    public long Id { get; set; }

    public Product Product { get; private set; } = null!;

    public IReadOnlyDictionary<long, string> Names { get; private set; } = new Dictionary<long, string>();

    public bool CanWrite => platform.Has(ProductsModule.Permissions.Write);

    public bool CanShare => platform.Has(PlatformPermissions.Share);

    public bool SeesPurchasePrices => products.SeesPurchasePrices;

    public string Currency => products.Currency;

    public string ShareUrl => $"/Shares/Create?type={ProductShare.Type}&id={Id}&returnUrl={Uri.EscapeDataString($"/products/Details?id={Id}")}";

    public async Task<IActionResult> OnGetAsync()
    {
        var product = await products.FindAsync(Id, HttpContext.RequestAborted);
        if (product is null)
        {
            return NotFound();
        }

        Product = product;
        Names = await users.NamesAsync(new[] { product.CreateUserId, product.UpdateUserId }.OfType<long>());
        ViewData["OwnHead"] = true;
        Head(product.Name, product.Number, ("Artikel & Lager", null), ("Artikel", "/products"), (product.Name, null));
        return Page();
    }

    public string Money(decimal? amount) => amount is { } value ? Fmt.Money(value, Currency) : "–";
}
