using MatBiz.Modules.Products.Data;
using MatBiz.Modules.Products.Services;

namespace MatBiz.Tests.Platform;

public sealed class ProductRulesTests
{
    [Theory]
    [InlineData("4006381333931", true)]
    [InlineData("4006 3813 3393 1", true)]
    [InlineData("96385074", true)]
    [InlineData("036000291452", true)]
    [InlineData("10012345678902", true)]
    [InlineData("4006381333932", false)]
    [InlineData("400638133393", false)]
    [InlineData("ABCDEFGH", false)]
    [InlineData("", false)]
    public void Gtin_checks_length_and_check_digit(string text, bool valid) => Assert.Equal(valid, Gtin.IsValid(text));

    [Fact]
    public void Margin_and_gross_price()
    {
        var p = new Product { SalesPrice = 10m, PurchasePrice = 6m, VatRate = 19m };
        Assert.Equal(40m, ProductService.Margin(p));
        Assert.Equal(11.90m, ProductService.Gross(p));
        Assert.Null(ProductService.Margin(new Product { SalesPrice = 0m, PurchasePrice = 1m }));
    }

    [Fact]
    public void The_export_leaves_out_the_purchase_price_without_the_right_and_defuses_formulas()
    {
        var products = new[] { new Product { Number = "A-00001", Name = "=HYPERLINK(\"x\")", SalesPrice = 10m, PurchasePrice = 6m, Tags = ["a", "b"] } };
        var without = ProductService.ToCsv(products, withPurchase: false);
        Assert.DoesNotContain("Einkaufspreis", without);
        Assert.DoesNotContain("6,00", without);
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", without);

        var with = ProductService.ToCsv(products, withPurchase: true);
        Assert.Contains("Einkaufspreis", with);
        Assert.Contains("6,00", with);
        Assert.Contains("40,00", with);
    }
}
