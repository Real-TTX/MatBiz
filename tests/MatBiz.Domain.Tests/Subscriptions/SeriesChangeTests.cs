using MatBill.Domain.Billing;
using MatBiz.Domain.Subscriptions;

namespace MatBiz.Domain.Tests.Subscriptions;

/// <summary>
/// The table of the interval changes (E-04): every pair of intervals, first dates from the 1st to the 31st, with and without an invoice, with and without skipped dates, one and two
/// changes in a row. No day is invoiced twice, and none is left out that is not over.
/// </summary>
public class SeriesChangeTests
{
    private static readonly RecurrenceInterval[] Intervals = Enum.GetValues<RecurrenceInterval>();

    /// <summary>In a leap year and before one, into February and into months of 30 and 31 days.</summary>
    private static readonly DateOnly[] Months = [new(2026, 1, 1), new(2026, 8, 1), new(2027, 3, 1), new(2027, 12, 1), new(2028, 1, 1)];

    private static readonly int[] Days = [1, 15, 28, 29, 30, 31];

    /// <summary>What becomes of the series before it is changed.</summary>
    public enum Story
    {
        /// <summary>The next date is to come, nothing was skipped.</summary>
        Plain,

        /// <summary>The next date is due today.</summary>
        Due,

        /// <summary>The next date failed for some days.</summary>
        Failed,

        /// <summary>It started late, was paused or the module was off: the dates of some time are skipped.</summary>
        Skipped,

        /// <summary>As <see cref="Skipped"/>, and the next date is today.</summary>
        SkippedToToday,
    }

    public static TheoryData<RecurrenceInterval, RecurrenceInterval> Pairs()
    {
        var pairs = new TheoryData<RecurrenceInterval, RecurrenceInterval>();
        foreach (var before in Intervals)
        {
            foreach (var after in Intervals)
            {
                pairs.Add(before, after);
            }
        }

        return pairs;
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Every_day_has_its_invoice_once(RecurrenceInterval before, RecurrenceInterval after)
    {
        var rows = 0;
        foreach (var (start, invoices, story) in Table())
        {
            var made = Model.Make(start, before, invoices, story);
            if (made is not { } model)
            {
                continue;
            }

            var once = model.Changed(after);
            once.Check($"{start:o} {before}->{after}, {invoices} invoices, {story}");
            rows++;
            foreach (var again in Intervals)
            {
                // two changes at once, with an invoice between them, and with some days between them
                once.Changed(again).Check($"{start:o} {before}->{after}->{again}, {invoices} invoices, {story}");
                once.Invoiced().Changed(again).Check($"{start:o} {before}->{after}, invoice, ->{again}, {invoices} invoices, {story}");
                if (once.Next > once.Today.AddDays(3))
                {
                    (once with { Today = once.Today.AddDays(3) }).Changed(again).Check($"{start:o} {before}->{after}, 3 days, ->{again}, {invoices} invoices, {story}");
                }
            }
        }

        Assert.True(rows > 300, $"{rows} rows");
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void There_and_back_at_once_is_the_series_it_was(RecurrenceInterval before, RecurrenceInterval after)
    {
        foreach (var (start, invoices, story) in Table().Where(row => row.Story is Story.Plain or Story.Due or Story.Failed))
        {
            var model = Model.Make(start, before, invoices, story)!.Value;
            Assert.Equal((start, invoices, story, model.Upcoming()), (start, invoices, story, model.Changed(after).Changed(before).Upcoming()));
        }
    }

    private static IEnumerable<(DateOnly Start, int Invoices, Story Story)> Table() =>
        from month in Months
        from day in Days
        where day <= DateTime.DaysInMonth(month.Year, month.Month)
        from invoices in new[] { 0, 1, 3 }
        from story in Enum.GetValues<Story>()
        select (month.AddDays(day - 1), invoices, story);

    /// <summary>A running series as the module stores it.</summary>
    private readonly record struct Model(DateOnly Start, RecurrenceInterval Interval, SeriesDates Series, DateOnly? InvoicedTo, DateOnly Today, DateOnly Before)
    {
        /// <summary>The first day without an invoice.</summary>
        private DateOnly Open => InvoicedTo?.AddDays(1) ?? Start;

        public DateOnly Next => Series.Next!.Value;

        public static Model? Make(DateOnly start, RecurrenceInterval interval, int invoices, Story story)
        {
            var model = new Model(start, interval, new SeriesDates(start, start.Day, start), null, start, start);
            for (var i = 0; i < invoices; i++)
            {
                model = model.Invoiced();
            }

            if (story is Story.Plain or Story.Due or Story.Failed)
            {
                return model with { Today = story switch { Story.Plain => model.Next.AddDays(-2), Story.Due => model.Next, _ => model.Next.AddDays(5) } };
            }

            // more than one date is skipped; the next one is to come, or today
            var today = Recurrence.After(model.Series.Anchor, interval, model.Next).AddDays(2);
            var next = Recurrence.OnOrAfter(model.Series.Anchor, interval, today);
            return model with { Series = model.Series with { Next = next }, Today = story == Story.Skipped ? today : next };
        }

        /// <summary>The invoice of the next date, on that day.</summary>
        public Model Invoiced()
        {
            var (from, to) = Recurrence.Period(Series.Anchor, Interval, Next);
            Assert.Equal(Next, from);
            Assert.True(from >= Open, $"{from:o} has its invoice already");
            var next = Recurrence.OnOrAfter(Series.Anchor, Interval, to.AddDays(1));
            var day = Interval == RecurrenceInterval.Weekly ? to.AddDays(1).Day : Series.Day;
            return this with { Series = new SeriesDates(Series.Anchor, day, next), InvoicedTo = to, Today = Today > from ? Today : from };
        }

        public Model Changed(RecurrenceInterval interval) => interval == Interval
            ? this with { Before = Next }
            : this with { Series = SeriesAnchor.Change(Series, Open, InvoicedTo is null ? Start : null, Interval, interval, Today), Interval = interval, Before = Next };

        public string Upcoming() => string.Join(", ", Recurrence.Upcoming(Series.Anchor, Interval, Next, 8).Select(d => d.ToString("o", System.Globalization.CultureInfo.InvariantCulture)));

        /// <summary>What has to hold after a change from the next date <see cref="Before"/>.</summary>
        public void Check(string row)
        {
            Assert.True(Next >= Open, $"{row}: {Next:o} has its invoice already, to {InvoicedTo:o}");
            Assert.True(Next <= Before, $"{row}: {Next:o} leaves out what came on {Before:o}");
            if (Before <= Today)
            {
                Assert.True(Next == Before, $"{row}: {Before:o} was due and became {Next:o}");
            }
            else
            {
                // only a period that is running already may stay without an invoice, and only after skipped dates
                Assert.True(Next >= Today, $"{row}: {Next:o} is over on {Today:o}");
                Assert.True(Before != Open || Next == Open, $"{row}: nothing was skipped, and {Open:o} became {Next:o}");
                Assert.True(Open >= Today ? Next == Open : Next < Longest(Today), $"{row}: on {Today:o} the next date is {Next:o}, open since {Open:o}");
            }

            // from there on the periods join
            var model = this;
            for (var i = 0; i < 6; i++)
            {
                var after = model.Invoiced();
                Assert.True(after.Next == after.Open, $"{row}: {after.Open:o} is left out before {after.Next:o}");
                model = after;
            }
        }

        private DateOnly Longest(DateOnly from) => Interval switch
        {
            RecurrenceInterval.Weekly => from.AddDays(7),
            RecurrenceInterval.Monthly => from.AddDays(31),
            RecurrenceInterval.Quarterly => from.AddDays(92),
            RecurrenceInterval.HalfYearly => from.AddDays(184),
            _ => from.AddDays(366),
        };
    }
}
