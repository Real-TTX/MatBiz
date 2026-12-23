using MatBiz.Domain.Documents;

namespace MatBiz.Domain.Tests.Documents;

public sealed class DiscountShareTests
{
    [Fact]
    public void The_parts_add_up_and_a_cent_goes_to_the_next_one()
    {
        // 7 x 100.00 less 10.00, one piece at a time
        var granted = 0m;
        var shares = new List<decimal>();
        for (var taken = 1m; taken <= 7m; taken++)
        {
            var share = DiscountShare.OfSuccessor(10m, [new DiscountLine(7m, 100m, 0m, taken, 1m)], 0m, granted);
            Assert.Equal(-share, DiscountShare.OfCounter(10m, [new DiscountLine(7m, 100m, 0m, taken, 1m)], -granted));
            shares.Add(share);
            granted += share;
        }

        Assert.Equal([1.43m, 1.43m, 1.43m, 1.42m, 1.43m, 1.43m, 1.43m], shares);
        Assert.Equal(10m, granted);
    }

    [Fact]
    public void A_deduction_carries_its_share_with_the_other_sign()
    {
        // 2 x 100.00 and -1 x 50.00 less 15.00: the goods carry 20.00 and the deduction brings 5.00 back, whichever comes first
        Assert.Equal((20m, -5m), (Of(goods: 2m, deduction: 0m, granted: 0m, now: "goods"), Of(goods: 2m, deduction: -1m, granted: 20m, now: "deduction")));
        Assert.Equal((-5m, 20m), (Of(goods: 0m, deduction: -1m, granted: 0m, now: "deduction"), Of(goods: 2m, deduction: -1m, granted: -5m, now: "goods")));

        // all of it was billed and the deduction taken back: billed again it brings its 5.00 back again
        Assert.Equal(-5m, Of(goods: 2m, deduction: -1m, granted: 15m + 5m, now: "deduction"));

        static decimal Of(decimal goods, decimal deduction, decimal granted, string now) => DiscountShare.OfSuccessor(
            15m,
            [new DiscountLine(2m, 100m, 0m, goods, now == "goods" ? goods : 0m), new DiscountLine(-1m, 50m, 0m, deduction, now == "goods" ? 0m : deduction)],
            0m,
            granted);
    }

    [Fact]
    public void What_a_correction_took_back_is_gone_and_counts_once()
    {
        // 10 x 100.00 less 100.00, 6 taken back with 60.00
        Assert.Equal(40m, DiscountShare.OfSuccessor(100m, [new DiscountLine(10m, 100m, 0m, 4m, 4m, -6m)], -60m, 0m));
        Assert.Equal(20m, DiscountShare.OfSuccessor(100m, [new DiscountLine(10m, 100m, 0m, 2m, 2m, -6m)], -60m, 0m));

        // two lines of 1000.00 less 200.00: the first was ordered whole, then half of it taken back, then billed whole through the order with
        // its 100.00; the second still has its 100.00, not 50.00
        Assert.Equal(100m, DiscountShare.OfSuccessor(200m, [new DiscountLine(10m, 100m, 0m, 10m, 0m, -5m), new DiscountLine(10m, 100m, 0m, 10m, 10m)], -50m, 100m));
    }

    [Fact]
    public void A_draft_of_a_correction_counts_by_the_value_of_its_pieces()
    {
        // two lines of 1000.00 less 200.00, drafts take back the first one: the second has its 100.00
        Assert.Equal(100m, DiscountShare.OfSuccessor(200m, [new DiscountLine(10m, 100m, 0m, 0m, 0m, -10m, -10m), new DiscountLine(10m, 100m, 0m, 10m, 10m)], 0m, 0m));

        // 10 x 100.00 less 100.00, 3 taken back with 30.00 and 2 in a draft: 50.00 for the other 5
        Assert.Equal(50m, DiscountShare.OfSuccessor(100m, [new DiscountLine(10m, 100m, 0m, 5m, 5m, -5m, -2m)], -30m, 0m));
    }

    [Fact]
    public void A_discount_changed_by_hand_is_caught_up_and_never_turned_around()
    {
        // 10 x 100.00 less 100.00, 5 pieces billed with a discount changed by hand
        Assert.Equal(80m, Of(taken: 8m, now: 3m, granted: 0m));
        Assert.Equal(100m, Of(taken: 10m, now: 5m, granted: 0m));
        Assert.Equal(0m, Of(taken: 8m, now: 3m, granted: 150m));
        Assert.Equal(0m, Of(taken: 10m, now: 5m, granted: 150m));

        static decimal Of(decimal taken, decimal now, decimal granted) => DiscountShare.OfSuccessor(100m, [new DiscountLine(10m, 100m, 0m, taken, now)], 0m, granted);
    }

    [Fact]
    public void Lines_worth_nothing_together_give_the_discount_to_the_last_document()
    {
        DiscountLine goods = new(1m, 100m, 0m, 1m, 1m), voucher = new(-1m, 100m, 0m, 0m, 0m);
        Assert.Equal(0m, DiscountShare.OfSuccessor(10m, [goods, voucher], 0m, 0m));
        Assert.Equal(10m, DiscountShare.OfSuccessor(10m, [goods with { Now = 0m }, voucher with { Taken = -1m, Now = -1m }], 0m, 0m));
        Assert.Equal(-10m, DiscountShare.OfCounter(10m, [goods, voucher with { Taken = -1m, Now = -1m }], 0m));
    }
}
