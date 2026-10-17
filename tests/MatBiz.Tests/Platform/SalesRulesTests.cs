using MatBiz.Modules.Sales.Data;
using MatBiz.Modules.Sales.Services;

namespace MatBiz.Tests.Platform;

public sealed class SalesRulesTests
{
    private static SalesLine Line(decimal quantity, decimal price, decimal discount = 0, decimal vat = 19)
    {
        var line = new SalesLine { Quantity = quantity, UnitPrice = price, DiscountPercent = discount, VatRate = vat };
        line.NetAmount = SalesService.LineNet(line);
        return line;
    }

    [Fact]
    public void A_line_is_quantity_times_price_less_discount_rounded_to_cents()
    {
        Assert.Equal(25.98m, Line(2, 12.99m).NetAmount);
        Assert.Equal(23.38m, Line(2, 12.99m, 10).NetAmount);
        Assert.Equal(0.33m, Line(1, 0.325m).NetAmount);
    }

    [Fact]
    public void The_vat_is_computed_once_per_rate_and_added_up()
    {
        var document = new SalesDocument { Lines = [Line(3, 10.01m), Line(1, 4.99m, vat: 7), Line(2, 0.05m), Line(1, 100m, vat: 0)] };
        SalesService.Totals(document);
        var groups = SalesService.VatGroups(document.Lines);
        Assert.Equal([19m, 7m, 0m], groups.Select(g => g.Rate));
        Assert.Equal(30.13m, groups[0].Net);
        Assert.Equal(5.72m, groups[0].Vat);
        Assert.Equal(0.35m, groups[1].Vat);
        Assert.Equal(135.12m, document.NetTotal);
        Assert.Equal(6.07m, document.VatTotal);
        Assert.Equal(141.19m, document.GrossTotal);
    }

    [Fact]
    public void Quotes_and_orders_have_their_own_ways()
    {
        Assert.Equal([SalesStatus.Sent], SalesService.NextSteps(new SalesDocument { Kind = SalesKind.Quote, Status = SalesStatus.Draft }));
        Assert.Equal([SalesStatus.Accepted, SalesStatus.Rejected], SalesService.NextSteps(new SalesDocument { Kind = SalesKind.Quote, Status = SalesStatus.Sent }));
        Assert.Empty(SalesService.NextSteps(new SalesDocument { Kind = SalesKind.Order, Status = SalesStatus.Completed }));
        Assert.Contains(SalesStatus.Cancelled, SalesService.NextSteps(new SalesDocument { Kind = SalesKind.Order, Status = SalesStatus.Confirmed }));
        Assert.True(SalesService.IsEditable(new SalesDocument { Status = SalesStatus.Open }));
        Assert.False(SalesService.IsEditable(new SalesDocument { Status = SalesStatus.Sent }));
    }
}
