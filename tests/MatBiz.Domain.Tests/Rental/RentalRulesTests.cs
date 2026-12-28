using MatBiz.Domain.Rental;

namespace MatBiz.Domain.Tests.Rental;

/// <summary>What is free on which days, what days cost, how they are billed in sections, the states of a contract and its deposit (E-12).</summary>
public sealed class RentalRulesTests
{
    private static readonly RentalPrices Tent = new(50m, 200m, 600m);

    private static DateOnly June(int day) => new(2026, 6, day);

    private static RentalPeriod InJune(int from, int to) => new(June(from), June(to));

    // ------------------------------------------------------------------------------------------------------------- what is free

    [Fact]
    public void Back_and_out_on_the_same_day_overlap()
    {
        var taken = new[] { new RentalUse(InJune(5, 10), 1) };
        Assert.Equal(0, RentalRules.Free(1, taken, InJune(10, 12)));
        Assert.Equal(1, RentalRules.Free(1, taken, InJune(11, 12)));
        Assert.Equal(0, RentalRules.Free(1, taken, InJune(1, 5)));
        Assert.Equal(1, RentalRules.Free(1, taken, InJune(1, 4)));
        Assert.Equal(0, RentalRules.Free(1, taken, InJune(7, 8)));
        Assert.Equal(0, RentalRules.Free(1, taken, InJune(1, 30)));
    }

    [Fact]
    public void Two_contracts_one_after_the_other_take_the_same_piece()
    {
        RentalUse[] taken = [new(InJune(1, 5), 3), new(InJune(6, 10), 4), new(InJune(9, 20), 2)];
        Assert.Equal(4, RentalRules.Free(10, taken, InJune(1, 30))); // 4 and 2 on the 9th and 10th
        Assert.Equal(7, RentalRules.Free(10, taken, InJune(1, 5)));
        Assert.Equal(8, RentalRules.Free(10, taken, InJune(11, 12)));
        Assert.Equal(10, RentalRules.Free(10, taken, InJune(21, 30)));
        Assert.Equal(0, RentalRules.Free(5, taken, InJune(1, 30))); // never less than nothing
    }

    [Fact]
    public void What_is_out_is_taken_until_it_is_back()
    {
        Assert.Equal(InJune(5, 10), RentalRules.Taken(InJune(5, 10), null, June(20)));
        Assert.Equal(InJune(5, 20), RentalRules.Taken(InJune(5, 10), June(5), June(20)));
        Assert.Equal(InJune(5, 10), RentalRules.Taken(InJune(5, 10), June(6), June(7)));
        Assert.Equal(InJune(3, 10), RentalRules.Taken(InJune(5, 10), June(3), June(7)));
    }

    // ------------------------------------------------------------------------------------------------------------- what it costs

    [Theory]
    [InlineData(1, 50)]
    [InlineData(3, 150)]
    [InlineData(5, 200)] // a week is cheaper than five days
    [InlineData(7, 200)]
    [InlineData(8, 250)]
    [InlineData(12, 400)] // two weeks
    [InlineData(22, 600)] // the month, not three weeks and a day
    [InlineData(30, 600)]
    public void A_piece_costs_the_cheapest_of_months_weeks_and_days(int days, int price) => Assert.Equal(price, RentalRules.Price(Tent, InJune(1, days)));

    [Fact]
    public void A_month_is_counted_from_the_first_day()
    {
        // 15 June to 14 August are two months, one day more is a day
        Assert.Equal(1200m, RentalRules.Price(Tent, new RentalPeriod(June(15), new DateOnly(2026, 8, 14))));
        Assert.Equal(1250m, RentalRules.Price(Tent, new RentalPeriod(June(15), new DateOnly(2026, 8, 15))));

        // from the last day of a month: until the day before the last one of the next
        Assert.Equal(600m, RentalRules.Price(Tent, new RentalPeriod(new DateOnly(2026, 1, 31), new DateOnly(2026, 2, 27))));
        Assert.Equal(650m, RentalRules.Price(Tent, new RentalPeriod(new DateOnly(2026, 1, 31), new DateOnly(2026, 2, 28))));
    }

    [Fact]
    public void Without_a_price_for_weeks_or_months_days_and_weeks_count()
    {
        Assert.Equal(1500m, RentalRules.Price(new RentalPrices(50m), InJune(1, 30)));
        Assert.Equal(900m, RentalRules.Price(new RentalPrices(50m, 200m), InJune(1, 30)));
        Assert.Equal(600m, RentalRules.Price(new RentalPrices(50m, null, 600m), InJune(1, 30)));
        Assert.Equal(150m, RentalRules.Price(new RentalPrices(50m, null, 600m), InJune(1, 3)));

        // a week that is dearer than its days is not taken, a day that costs nothing costs nothing
        Assert.Equal(350m, RentalRules.Price(new RentalPrices(50m, 900m), InJune(1, 7)));
        Assert.Equal(0m, RentalRules.Price(new RentalPrices(0m, 200m, 600m), InJune(1, 30)));
        Assert.Equal(0m, RentalRules.Price(Tent, new RentalPeriod(June(2), June(1))));
    }

    [Fact]
    public void A_day_more_never_costs_less()
    {
        foreach (var prices in new[] { Tent, new RentalPrices(19.90m, 99m, 310m), new RentalPrices(5m, 40m, 20m), new RentalPrices(7m, null, 100m) })
        {
            var before = 0m;
            for (var days = 1; days <= 400; days++)
            {
                var price = RentalRules.Price(prices, new RentalPeriod(new DateOnly(2026, 1, 31), new DateOnly(2026, 1, 30).AddDays(days)));
                Assert.True(price >= before, $"{prices}: {days} days cost {price}, one less {before}");
                before = price;
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------- how it is billed

    [Fact]
    public void The_sections_follow_the_cycle_and_the_last_one_is_shorter()
    {
        var weeks = new RentalPeriod(June(1), new DateOnly(2026, 8, 9)); // ten weeks
        Assert.Equal([new RentalSection(weeks, RentalRules.Price(Tent, weeks))], RentalRules.Sections(Tent, weeks, RentalCycle.AtEnd, []));

        var monthly = RentalRules.Sections(Tent, weeks, RentalCycle.Monthly, []);
        Assert.Equal([InJune(1, 30), new RentalPeriod(new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31)), new RentalPeriod(new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 9))], monthly.Select(s => s.Period));
        Assert.Equal([600m, 600m, 300m], monthly.Select(s => s.Amount)); // nine days: a week and two days

        var weekly = RentalRules.Sections(Tent, InJune(1, 17), RentalCycle.Weekly, []);
        Assert.Equal([InJune(1, 7), InJune(8, 14), InJune(15, 17)], weekly.Select(s => s.Period));
        Assert.Equal([200m, 200m, 150m], weekly.Select(s => s.Amount));
    }

    [Fact]
    public void Only_what_is_over_and_not_billed_is_open()
    {
        var line = InJune(1, 17);
        Assert.Empty(RentalRules.Sections(Tent, line, RentalCycle.Weekly, [], June(6)));
        Assert.Equal([InJune(1, 7)], RentalRules.Sections(Tent, line, RentalCycle.Weekly, [], June(7)).Select(s => s.Period));
        Assert.Equal([InJune(8, 14)], RentalRules.Sections(Tent, line, RentalCycle.Weekly, [InJune(1, 7)], June(16)).Select(s => s.Period));
        Assert.Equal([InJune(8, 14), InJune(15, 17)], RentalRules.Sections(Tent, line, RentalCycle.Weekly, [InJune(1, 7)], June(17)).Select(s => s.Period));
        Assert.Empty(RentalRules.Sections(Tent, line, RentalCycle.AtEnd, [], June(16)));
        Assert.Empty(RentalRules.Sections(Tent, line, RentalCycle.Weekly, [InJune(1, 7), InJune(8, 14), InJune(15, 17)]));
    }

    /// <summary>However often it is billed, taken back, made longer or billed another way: the parts come to the price of the whole.</summary>
    [Fact]
    public void All_sections_together_cost_what_the_whole_line_does()
    {
        foreach (var prices in new[] { Tent, new RentalPrices(19.99m, 99.95m, 310.10m), new RentalPrices(40m, 100m, 250m) })
        {
            foreach (var cycle in Enum.GetValues<RentalCycle>())
            {
                var period = new RentalPeriod(new DateOnly(2026, 1, 31), new DateOnly(2026, 5, 7));
                Assert.Equal(RentalRules.Price(prices, period), RentalRules.Sections(prices, period, cycle, []).Sum(s => s.Amount));

                // billed until the end of a shorter line, then made longer
                var shorter = period with { To = new DateOnly(2026, 3, 11) };
                var first = RentalRules.Sections(prices, shorter, cycle, []);
                var rest = RentalRules.Sections(prices, period, cycle, first.Select(s => s.Period));
                Assert.Equal(RentalRules.Price(prices, period), first.Concat(rest).Sum(s => s.Amount));
                Assert.All(rest, r => Assert.DoesNotContain(first, f => f.Period.Touches(r.Period)));

                // one in the middle is taken back and billed again
                var all = RentalRules.Sections(prices, period, cycle, []);
                var back = all[all.Count / 2];
                Assert.Equal([back], RentalRules.Sections(prices, period, cycle, all.Except([back]).Select(s => s.Period)));

                // another cycle in between
                var other = RentalRules.Sections(prices, period, RentalCycle.Weekly, first.Select(s => s.Period));
                Assert.Equal(RentalRules.Price(prices, period), first.Concat(other).Sum(s => s.Amount));
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------- states, checks, deposit

    [Fact]
    public void Statuses_follow_the_flow()
    {
        Assert.Equal([RentalStatus.Reserved, RentalStatus.Cancelled], RentalRules.NextStatuses(RentalStatus.Draft));
        Assert.Equal([RentalStatus.Out, RentalStatus.Cancelled], RentalRules.NextStatuses(RentalStatus.Reserved));
        Assert.Equal([RentalStatus.Returned], RentalRules.NextStatuses(RentalStatus.Out));
        Assert.Equal([RentalStatus.Closed], RentalRules.NextStatuses(RentalStatus.Returned));
        Assert.Empty(RentalRules.NextStatuses(RentalStatus.Closed));
        Assert.Empty(RentalRules.NextStatuses(RentalStatus.Cancelled));
        Assert.False(RentalRules.CanFollow(RentalStatus.Out, RentalStatus.Cancelled));
        Assert.False(RentalRules.CanFollow(RentalStatus.Draft, RentalStatus.Out));
        Assert.True(RentalRules.CanFollow(RentalStatus.Reserved, RentalStatus.Out));

        Assert.Equal([RentalStatus.Reserved, RentalStatus.Out], Enum.GetValues<RentalStatus>().Where(RentalRules.Holds));
        Assert.Equal([RentalStatus.Out, RentalStatus.Returned], Enum.GetValues<RentalStatus>().Where(RentalRules.IsBillable));
    }

    [Fact]
    public void A_line_has_pieces_and_days()
    {
        Assert.Null(RentalRules.Check(1, InJune(3, 3)));
        Assert.Equal(RentalLineProblem.Quantity, RentalRules.Check(0, InJune(1, 2)));
        Assert.Equal(RentalLineProblem.Quantity, RentalRules.Check(RentalRules.MaxQuantity + 1, InJune(1, 2)));
        Assert.Equal(RentalLineProblem.Period, RentalRules.Check(1, InJune(2, 1)));
        Assert.Equal(RentalLineProblem.Period, RentalRules.Check(1, new RentalPeriod(new DateOnly(1999, 12, 31), June(1))));
        Assert.Equal(RentalLineProblem.Period, RentalRules.Check(1, new RentalPeriod(June(1), new DateOnly(2200, 1, 1))));
        Assert.Equal(RentalLineProblem.Length, RentalRules.Check(1, new RentalPeriod(June(1), June(1).AddDays(RentalRules.MaxDays))));
        Assert.True(RentalRules.IsPrice(0m));
        Assert.True(RentalRules.IsPrice(12.34m));
        Assert.False(RentalRules.IsPrice(12.345m));
        Assert.False(RentalRules.IsPrice(-1m));
        Assert.False(RentalRules.IsPrice(RentalRules.MaxPrice + 1m));
    }

    [Fact]
    public void What_is_held_of_a_deposit_is_what_came_less_what_went()
    {
        Assert.Equal(0m, RentalRules.Held([]));
        Assert.Equal(120m, RentalRules.Held([(RentalDepositKind.Received, 200m), (RentalDepositKind.Retained, 50m), (RentalDepositKind.Refunded, 30m)]));
    }
}
