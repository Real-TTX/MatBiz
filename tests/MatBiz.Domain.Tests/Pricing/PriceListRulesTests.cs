using MatBiz.Domain.Pricing;

namespace MatBiz.Domain.Tests.Pricing;

/// <summary>Which price list gives the price (E-15), as a table: each row names the lists of a customer and the price that comes out.</summary>
public sealed class PriceListRulesTests
{
    private static readonly DateOnly Day = new(2026, 6, 15);

    /// <summary>
    /// The lists of a row, one per word: <c>C</c> for the contact or <c>G</c> for its group, the rank, a colon and what the list says: prices <c>min=price</c> joined by
    /// <c>+</c>, <c>-n%</c> the discount, <c>nothing</c>; <c>!</c> at the end switches it off, <c>&lt;</c> ended yesterday, <c>&gt;</c> begins tomorrow, <c>=</c> applies today only.
    /// </summary>
    [Theory]
    [InlineData("", 1, null, "no list")]
    [InlineData("G1:1=80", 1, "80", "the list of the group")]
    [InlineData("G1:1=70 C9:1=80", 1, "80", "the contact comes before the group, whatever rank and price")]
    [InlineData("C2:1=70 C1:1=80", 1, "80", "the smaller rank comes first")]
    [InlineData("C1:1=71 C1:1=72", 1, "71", "the same rank: the code decides, always the same way")]
    [InlineData("C1:1=90+10=80+100=70", 1, "90", "the first quantity")]
    [InlineData("C1:1=90+10=80+100=70", 9.999, "90", "just below a quantity")]
    [InlineData("C1:1=90+10=80+100=70", 10, "80", "exactly a quantity")]
    [InlineData("C1:1=90+10=80+100=70", 500, "70", "the largest quantity reached")]
    [InlineData("C1:1=90+10=95", 10, "95", "the largest quantity reached, not the lowest price")]
    [InlineData("C1:10=80", 9, null, "the quantity is not reached and the list has no discount")]
    [InlineData("C1:10=80+-5%", 9, "95", "the discount of the list where its price does not reach")]
    [InlineData("C1:-10%", 1, "90", "the discount alone")]
    [InlineData("C1:10=80 G1:1=85", 9, "85", "a list without a price leaves it to the next one")]
    [InlineData("C1:nothing G1:-10%", 1, "90", "also to a discount")]
    [InlineData("C1:1=70! G1:1=85", 1, "85", "an inactive list")]
    [InlineData("C1:1=70< G1:1=85", 1, "85", "a list that ended yesterday")]
    [InlineData("C1:1=70> G1:1=85", 1, "85", "a list that begins tomorrow")]
    [InlineData("C1:1=70=", 1, "70", "both days of the period count")]
    [InlineData("C1:1=90+10=80+100=70", -1, "90", "goods taken back: the price of one piece")]
    [InlineData("C1:1=90+10=80+100=70", -9.999, "90", "goods taken back: just below a quantity")]
    [InlineData("C1:1=90+10=80+100=70", -10, "80", "goods taken back: exactly a quantity")]
    [InlineData("C1:1=80 G1:-10%", -2, "80", "goods taken back: a discount behind it does not take its place")]
    [InlineData("C1:1=0", 1, "0", "for nothing is a price")]
    [InlineData("C1:1=120", 1, "120", "a higher price than the item's")]
    public void The_list_that_gives_the_price(string lists, double quantity, string? price, string why)
    {
        var found = PriceListRules.Resolve(Read(lists), 100m, (decimal)quantity, Day, PriceMode.Net, 19m);
        Assert.True((price is null ? null : (decimal?)decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture)) == found?.Price, $"{why}: {found?.Price}");
    }

    [Theory]
    [InlineData(PriceMode.Net, PriceMode.Net, 10.0270, 10.0270)]
    [InlineData(PriceMode.Gross, PriceMode.Gross, 11.90, 11.90)]
    [InlineData(PriceMode.Net, PriceMode.Gross, 10.00, 11.90)]
    [InlineData(PriceMode.Gross, PriceMode.Net, 11.90, 10.00)]
    public void A_price_is_turned_into_the_mode_of_the_document(PriceMode list, PriceMode document, double price, double expected) =>
        Assert.Equal((decimal)expected, PriceListRules.Resolve([List("A", steps: [new PriceStep(1m, (decimal)price)]) with { PriceMode = list }], null, 1m, Day, document, 19m)?.Price);

    [Fact]
    public void A_small_business_turns_nothing_and_without_a_rate_there_is_no_price()
    {
        var gross = List("A", steps: [new PriceStep(1m, 11.905m)]) with { PriceMode = PriceMode.Gross };
        Assert.Equal(11.905m, PriceListRules.Resolve([gross], null, 1m, Day, PriceMode.Net, 0m)?.Price);
        Assert.Null(PriceListRules.Resolve([gross], null, 1m, Day, PriceMode.Net, null));
        Assert.Equal(11.905m, PriceListRules.Resolve([gross], null, 1m, Day, PriceMode.Gross, null)?.Price);

        // the agreed price is not known then: a list behind it does not take its place
        Assert.Null(PriceListRules.Resolve([gross, List("B", rank: 2, steps: [new PriceStep(1m, 5m)])], null, 1m, Day, PriceMode.Net, null));
    }

    [Fact]
    public void The_discount_needs_a_price_of_the_item_and_is_already_in_the_mode_of_the_document()
    {
        var list = List("A") with { DiscountPercent = 10m, PriceMode = PriceMode.Net };
        Assert.Null(PriceListRules.Resolve([list], null, 1m, Day, PriceMode.Gross, 19m));
        var found = PriceListRules.Resolve([list], 11.90m, 1m, Day, PriceMode.Gross, 19m);
        Assert.Equal((10.71m, null), (found!.Price, found.Step));
        Assert.Null(PriceListRules.Resolve([list with { DiscountPercent = 0m }], 11.90m, 1m, Day, PriceMode.Gross, 19m));
        Assert.Equal(0m, PriceListRules.Resolve([list with { DiscountPercent = 100m }], 11.90m, 1m, Day, PriceMode.Gross, 19m)!.Price);
    }

    [Theory]
    [InlineData("9.99", 5, "10.49")]
    [InlineData("9.99", -5, "9.49")]
    [InlineData("0.0125", 10, "0.0138")]
    [InlineData("10.00", 0.05, "10.01")]
    [InlineData("10.00", -100, "0.00")]
    [InlineData("0", 50, "0")]
    public void A_surcharge_rounds_the_price_once(string price, double percent, string expected)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal(decimal.Parse(expected, culture), PriceListRules.Adjust(decimal.Parse(price, culture), (decimal)percent));
    }

    private static AssignedPriceList List(string code, bool contact = true, int rank = 1, params PriceStep[] steps) => new(Guid.CreateVersion7(), code, contact, rank, PriceMode.Net, steps);

    private static List<AssignedPriceList> Read(string text)
    {
        var lists = new List<AssignedPriceList>();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var (head, body) = (word.Split(':')[0], word.Split(':')[1]);
            var end = body[^1];
            body = end is '!' or '<' or '>' or '=' ? body[..^1] : body;
            var list = List(((char)('A' + lists.Count)).ToString(), head[0] == 'C', int.Parse(head[1..], System.Globalization.CultureInfo.InvariantCulture));
            var steps = new List<PriceStep>();
            foreach (var part in body.Split('+').Where(p => p != "nothing"))
            {
                if (part[0] == '-')
                {
                    list = list with { DiscountPercent = decimal.Parse(part[1..^1], System.Globalization.CultureInfo.InvariantCulture) };
                    continue;
                }

                var numbers = part.Split('=').Select(n => decimal.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToList();
                steps.Add(new PriceStep(numbers[0], numbers[1]));
            }

            lists.Add(list with
            {
                Steps = steps,
                IsActive = end != '!',
                ValidFrom = end == '>' ? Day.AddDays(1) : end == '=' ? Day : null,
                ValidTo = end == '<' ? Day.AddDays(-1) : end == '=' ? Day : null,
            });
        }

        // the order they come in does not matter
        lists.Reverse();
        return lists;
    }
}
