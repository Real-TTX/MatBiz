using MatBiz.Domain.Used;

namespace MatBiz.Domain.Tests.Used;

/// <summary>An invoice under the margin scheme with its credit notes and cash discounts (E-01): the same facts give the same entries, whenever they are booked.</summary>
public sealed class MarginFamilyTests
{
    private static readonly Guid Invoice = Id(1);

    private static readonly Guid A = Id(11);

    private static readonly Guid B = Id(12);

    [Fact]
    public void A_line_without_a_known_price_has_its_part_of_the_cash_discount_too()
    {
        // 2 % of 749.00 are 14.98: 8.98 of 449.00 and 6.00 of 300.00
        var book = new Book(new(A, 1m, 449m, new(1m, 449m, 249m, 19m)), new(B, 1m, 300m));
        var payment = Discount(5, 1, 14.98m);
        book.Follow(payment);
        Assert.Equal(new MarginAmounts(1m, 440.02m, 249m, 191.02m, 160.52m, 30.50m), book.Of(A));
        Assert.Equal(8.98m, Assert.Single(book.Entries, e => e.Source == payment.Source).Discount);

        // the price of the other one becomes known: 100.00 less 6.00, and nothing more at the first one
        book.Know(B, 200m);
        book.Follow(payment);
        Assert.Equal(new MarginAmounts(1m, 440.02m, 249m, 191.02m, 160.52m, 30.50m), book.Of(A));
        Assert.Equal(new MarginAmounts(1m, 294m, 200m, 94m, 78.99m, 15.01m), book.Of(B));

        // taken back, each has back what it had given
        book.Follow(payment, Discount(6, 2, -14.98m) with { Reverses = payment.Source });
        Assert.Equal(new MarginAmounts(1m, 449m, 249m, 200m, 168.07m, 31.93m), book.Of(A));
        Assert.Equal(new MarginAmounts(1m, 300m, 200m, 100m, 84.03m, 15.97m), book.Of(B));
    }

    [Fact]
    public void A_cash_discount_taken_back_while_a_price_is_missing_leaves_nothing()
    {
        var book = new Book(new(A, 1m, 449m, new(1m, 449m, 249m, 19m)), new(B, 1m, 300m));
        MarginFact[] facts = [Discount(5, 1, 14.98m), Discount(6, 2, -14.98m) with { Reverses = Id(5) }];
        book.Follow(facts);
        Assert.Equal(200m, book.Of(A).Margin);
        Assert.Equal([8.98m, -8.98m], book.Entries.Where(e => e.Source != Invoice).Select(e => e.Discount));

        book.Know(B, 200m);
        book.Follow(facts);
        Assert.Equal([6m, -6m], book.Entries.Where(e => e.Source != Invoice && e.Line == B).Select(e => e.Discount));
        Assert.Equal((200m, 100m), (book.Of(A).Margin, book.Of(B).Margin));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_cash_discount_is_spread_by_what_was_sold_when_it_was_booked(bool atOnce)
    {
        // 4.00 on 100.00 and 100.00, then the first one comes back: 2.00 stay at the second one, not 4.00
        var book = Two();
        var payment = Discount(5, 1, 4m);
        var note = Note(6, 2, (A, -1m));
        if (atOnce)
        {
            book.Follow(payment);
        }

        book.Follow(note, payment);
        Assert.Equal(MarginAmounts.Zero, book.Of(A));
        Assert.Equal(new MarginAmounts(1m, 98m, 50m, 48m, 40.34m, 7.66m), book.Of(B));
        Assert.Equal([2m, 0m], book.Entries.Where(e => e.Line == A && e.Source != Invoice).Select(e => e.Discount));

        // the other way round nothing of the discount is for what is gone
        var other = Two();
        other.Follow(note, payment with { At = Time(3) });
        Assert.Equal(new MarginAmounts(1m, 96m, 50m, 46m, 38.66m, 7.34m), other.Of(B));
    }

    [Fact]
    public void A_credit_note_that_becomes_known_late_changes_no_share_that_is_booked()
    {
        var book = Two();
        var payment = Discount(5, 2, 4m);
        book.Follow(payment);
        book.Follow(Note(6, 1, (A, -1m)), payment);
        Assert.Equal(4m, book.Entries.Where(e => e.Source == payment.Source).Sum(e => e.Discount));
        Assert.Equal((0m, 98m), (book.Of(A).SalePrice, book.Of(B).SalePrice));
        Assert.Empty(book.Follow(Note(6, 1, (A, -1m)), payment));
    }

    [Fact]
    public void A_cancellation_takes_the_discounts_back_where_they_are()
    {
        // the payments take what stands back with a booking of their own that names no other
        var book = Two();
        MarginFact[] facts = [Discount(5, 1, 3.33m), Note(6, 2, (A, -1m), (B, -1m)), Discount(7, 3, -3.33m)];
        foreach (var known in new[] { 1, 2, 3 })
        {
            book.Follow(facts[..known]);
        }

        Assert.Equal((MarginAmounts.Zero, MarginAmounts.Zero), (book.Of(A), book.Of(B)));
        Assert.Equal((0m, 0m), (book.DiscountOf(A), book.DiscountOf(B)));
    }

    [Fact]
    public void At_the_same_moment_credit_notes_come_first_and_a_reversal_last()
    {
        var book = Two();
        book.Follow(Discount(7, 1, -4m) with { Reverses = Id(5) }, Discount(5, 1, 4m), Note(6, 1, (A, -1m)));
        Assert.Equal([Invoice, Invoice, Id(6), Id(5), Id(7)], book.Entries.Select(e => e.Source));
        Assert.Equal(50m, book.Of(B).Margin);
    }

    /// <summary>
    /// Invoices of one to four lines with credit notes, cash discounts, reversals and cancellations at random, prices known at once or later, booked at once or after some
    /// time: the entries are always those of booking everything in one go at the end.
    /// </summary>
    [Fact]
    public void Whatever_happens_and_whenever_it_is_booked_the_entries_are_the_same()
    {
        for (var seed = 0; seed < 3000; seed++)
        {
            var random = new Random(seed);
            var sales = Enumerable.Range(0, random.Next(1, 5)).ToDictionary(
                i => Id(100 + i),
                _ => new MarginSale(random.Next(1, 6), random.Next(1, 90_000) / 100m, random.Next(0, 60_000) / 100m, random.Next(4) == 0 ? 7m : 19m));
            var live = new Book([.. sales.Select(s => new MarginFamilyLine(s.Key, s.Value.Quantity, s.Value.SalePrice, random.Next(3) == 0 ? null : s.Value))]);
            var facts = new List<MarginFact>();
            var left = sales.ToDictionary(s => s.Key, s => s.Value.Quantity);
            var open = new Dictionary<Guid, decimal>();
            for (var step = 1; step <= 12; step++)
            {
                switch (random.Next(5))
                {
                    case 0 when left.Any(l => l.Value > 0m):
                        var line = left.Where(l => l.Value > 0m).ElementAt(random.Next(left.Count(l => l.Value > 0m))).Key;
                        var back = random.Next(1, (int)left[line] + 1);
                        left[line] -= back;
                        facts.Add(Note(1000 + step, step, (line, -back)));
                        break;
                    case 1 or 2 when left.Any(l => l.Value > 0m):
                        var discount = random.Next(1, 3000) / 100m;
                        open[Id(1000 + step)] = discount;
                        facts.Add(Discount(1000 + step, step, discount));
                        break;
                    case 3 when open.Count > 0:
                        var (reversed, amount) = open.ElementAt(random.Next(open.Count));
                        open.Remove(reversed);
                        facts.Add(Discount(1000 + step, step, -amount) with { Reverses = reversed });
                        break;
                    case 4 when live.Unknown() is { } gap:
                        live.Know(gap, sales[gap]);
                        break;
                }

                // the module is off, or the event is late
                if (random.Next(3) != 0)
                {
                    live.Follow([.. facts]);
                }
            }

            while (live.Unknown() is { } gap)
            {
                live.Know(gap, sales[gap]);
            }

            live.Follow([.. facts]);
            var caughtUp = new Book([.. sales.Select(s => new MarginFamilyLine(s.Key, s.Value.Quantity, s.Value.SalePrice, s.Value))]);
            caughtUp.Follow([.. facts]);
            Assert.Equal(Sorted(caughtUp), Sorted(live));
            Assert.Empty(live.Follow([.. facts]));
            Assert.All(facts, f => Assert.Equal(f.Discount, live.Entries.Where(e => e.Source == f.Source).Sum(e => e.Discount)));
            Assert.All(sales, s => Assert.Equal(MarginScheme.State(s.Value, left[s.Key], live.DiscountOf(s.Key)), live.Of(s.Key)));
            Assert.Equal(open.Values.Sum(), sales.Keys.Sum(live.DiscountOf));

            // everything back: nothing is left, at no line and of no amount
            facts.Add(Note(2000, 20, [.. left.Where(l => l.Value > 0m).Select(l => (l.Key, -l.Value))]));
            if (open.Count > 0)
            {
                facts.Add(Discount(2001, 21, -open.Values.Sum()));
            }

            live.Follow([.. facts]);
            Assert.All(sales.Keys, l => Assert.Equal((MarginAmounts.Zero, 0m), (live.Of(l), live.DiscountOf(l))));
        }

        static List<MarginEntry> Sorted(Book book) => [.. book.Entries.OrderBy(e => e.Line).ThenBy(e => e.Source)];
    }

    private static Book Two() => new(new(A, 1m, 100m, new(1m, 100m, 50m, 19m)), new(B, 1m, 100m, new(1m, 100m, 50m, 19m)));

    private static Guid Id(int n) => new(n, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]);

    private static DateTime Time(int hour) => new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc).AddHours(hour);

    private static MarginFact Discount(int id, int hour, decimal amount) => new(Id(id), Time(hour)) { Discount = amount };

    private static MarginFact Note(int id, int hour, params (Guid Line, decimal Quantity)[] lines) => new(Id(id), Time(hour)) { Quantities = lines.ToDictionary(l => l.Line, l => l.Quantity) };

    /// <summary>What is booked of one invoice: the sales as soon as their price is known, then what is missing.</summary>
    private sealed class Book(params MarginFamilyLine[] lines)
    {
        public List<MarginEntry> Entries { get; } = [];

        public IReadOnlyList<MarginEntry> Follow(params MarginFact[] facts)
        {
            Entries.AddRange(lines.Where(l => l.Sale is not null && !Entries.Exists(e => e.Line == l.Id)).Select(l => new MarginEntry(Invoice, l.Id, 0m, MarginScheme.State(l.Sale!, l.Quantity))).ToList());
            var missing = MarginFamily.Missing(lines, facts, Entries);
            Entries.AddRange(missing);
            return missing;
        }

        public Guid? Unknown() => Array.Find(lines, l => l.Sale is null)?.Id;

        public void Know(Guid line, decimal purchasePrice)
        {
            var known = Array.Find(lines, l => l.Id == line)!;
            Know(line, new MarginSale(known.Quantity, known.SalePrice, purchasePrice, 19m));
        }

        public void Know(Guid line, MarginSale sale)
        {
            var index = Array.FindIndex(lines, l => l.Id == line);
            lines[index] = lines[index] with { Sale = sale };
        }

        public MarginAmounts Of(Guid line) => Entries.Where(e => e.Line == line).Aggregate(MarginAmounts.Zero, (sum, e) => sum.Plus(e.Amounts));

        public decimal DiscountOf(Guid line) => Entries.Where(e => e.Line == line).Sum(e => e.Discount);
    }
}
