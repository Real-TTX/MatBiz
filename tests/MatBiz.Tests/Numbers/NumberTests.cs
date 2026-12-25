using MatBill.Domain.Billing;
using MatBiz.Contracts;
using MatBiz.Contracts.Numbers;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Texts;
using MatBiz.Sample.Data;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Numbers;

/// <summary>Handing out numbers (<see cref="INumbers"/>) and the ranges of a company (<see cref="NumberRangeService"/>), against PostgreSQL.</summary>
[Collection(NumbersCollection.Name)]
public sealed class NumberTests(NumbersFactory app)
{
    private static readonly DateOnly Day = new(2026, 6, 15);

    [DatabaseFact]
    public async Task Twenty_numbers_taken_at_once_are_twenty_different_numbers_without_a_gap()
    {
        var actor = TestActors.Admin(NumbersFactory.NewCompany());
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // twenty transactions, each in a scope and on a connection of its own, start together and hold their number a moment before they commit
        var takers = Enumerable.Range(0, 20).Select(_ => Task.Run(() => app.AsAsync(actor, async sp =>
        {
            await start.Task;
            var db = sp.GetRequiredService<SampleDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var number = await sp.GetRequiredService<INumbers>().NextAsync(db, TallyModule.Slip, Day);
            await Task.Delay(Random.Shared.Next(5, 25));
            await transaction.CommitAsync();
            return number;
        }))).ToList();
        start.SetResult();
        var numbers = await Task.WhenAll(takers);

        Assert.Equal(
            Enumerable.Range(1, 20).Select(n => $"T-2026-{n:0000}"),
            numbers.Order(StringComparer.Ordinal));
        Assert.Equal("T-2026-0021", await app.TakeAsync(actor, TallyModule.Slip, Day));
    }

    [DatabaseFact]
    public async Task Numbers_taken_at_once_with_some_transactions_failing_leave_no_gap()
    {
        var actor = TestActors.Admin(NumbersFactory.NewCompany());
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var takers = Enumerable.Range(0, 15).Select(i => Task.Run(() => app.AsAsync(actor, async sp =>
        {
            await start.Task;
            var db = sp.GetRequiredService<SampleDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var number = await sp.GetRequiredService<INumbers>().NextAsync(db, TallyModule.Plain, Day);
            await Task.Delay(Random.Shared.Next(5, 25));
            if (i % 3 == 0)
            {
                // a save that fails: its number goes back to the one waiting next
                await transaction.RollbackAsync();
                return null;
            }

            await transaction.CommitAsync();
            return number;
        }))).ToList();
        start.SetResult();
        var kept = (await Task.WhenAll(takers)).OfType<string>().Order(StringComparer.Ordinal).ToList();

        Assert.Equal(Enumerable.Range(1, 10).Select(n => $"P-{n:00000}"), kept);
    }

    [DatabaseFact]
    public async Task A_transaction_that_fails_gives_its_number_back()
    {
        var actor = TestActors.Admin(NumbersFactory.NewCompany());
        Assert.Equal("T-2026-0001", await app.TakeAsync(actor, TallyModule.Slip, Day));

        var lost = await app.TakeAsync(actor, TallyModule.Slip, Day, commit: false);

        Assert.Equal("T-2026-0002", lost);
        Assert.Equal("T-2026-0002", await app.TakeAsync(actor, TallyModule.Slip, Day));
    }

    [DatabaseFact]
    public async Task Taking_a_number_outside_a_transaction_is_refused()
    {
        var actor = TestActors.Admin(NumbersFactory.NewCompany());

        await Assert.ThrowsAsync<InvalidOperationException>(() => app.AsAsync(actor, sp =>
            sp.GetRequiredService<INumbers>().NextAsync(sp.GetRequiredService<SampleDbContext>(), TallyModule.Slip, Day)));

        // nothing was counted
        Assert.Equal("T-2026-0001", await app.TakeAsync(actor, TallyModule.Slip, Day));
    }

    [DatabaseFact]
    public async Task The_counter_starts_again_with_the_year_or_the_month_of_the_pattern()
    {
        var actor = TestActors.Admin(NumbersFactory.NewCompany());

        // by year
        Assert.Equal("T-2026-0001", await app.TakeAsync(actor, TallyModule.Slip, new DateOnly(2026, 12, 30)));
        Assert.Equal("T-2026-0002", await app.TakeAsync(actor, TallyModule.Slip, new DateOnly(2026, 12, 31)));
        Assert.Equal("T-2027-0001", await app.TakeAsync(actor, TallyModule.Slip, new DateOnly(2027, 1, 1)));
        Assert.Equal("T-2026-0003", await app.TakeAsync(actor, TallyModule.Slip, new DateOnly(2026, 12, 31)));

        // by month
        Assert.Equal("M-2606-001", await app.TakeAsync(actor, TallyModule.Monthly, new DateOnly(2026, 6, 30)));
        Assert.Equal("M-2607-001", await app.TakeAsync(actor, TallyModule.Monthly, new DateOnly(2026, 7, 1)));
        Assert.Equal("M-2607-002", await app.TakeAsync(actor, TallyModule.Monthly, new DateOnly(2026, 7, 15)));

        // without a period: one counter for ever
        Assert.Equal("P-00001", await app.TakeAsync(actor, TallyModule.Plain, new DateOnly(2026, 12, 31)));
        Assert.Equal("P-00002", await app.TakeAsync(actor, TallyModule.Plain, new DateOnly(2027, 1, 1)));
    }

    /// <summary>R-07: a document keeps the counter and its period, which the number alone does not tell once the pattern changed.</summary>
    [DatabaseFact]
    public async Task A_number_that_is_taken_says_how_it_was_counted()
    {
        var actor = TestActors.Admin(NumbersFactory.NewCompany());
        Task<TakenNumber> TakenAsync(string range) => app.AsAsync(actor, async sp =>
        {
            var db = sp.GetRequiredService<SampleDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var taken = await sp.GetRequiredService<INumbers>().TakeAsync(db, range, Day);
            await transaction.CommitAsync();
            return taken;
        });

        Assert.Equal(new TakenNumber("T-2026-0001", 1, "2026"), await TakenAsync(TallyModule.Slip));
        Assert.Equal(new TakenNumber("T-2026-0002", 2, "2026"), await TakenAsync(TallyModule.Slip));
        Assert.Equal(new TakenNumber("M-2606-001", 1, "2026-06"), await TakenAsync(TallyModule.Monthly));
        Assert.Equal(new TakenNumber("P-00001", 1, string.Empty), await TakenAsync(TallyModule.Plain));
    }

    [DatabaseFact]
    public async Task Two_companies_count_on_their_own()
    {
        var a = TestActors.Admin(NumbersFactory.NewCompany());
        var b = TestActors.Admin(NumbersFactory.NewCompany());

        Assert.Equal("T-2026-0001", await app.TakeAsync(a, TallyModule.Slip, Day));
        Assert.Equal("T-2026-0002", await app.TakeAsync(a, TallyModule.Slip, Day));
        Assert.Equal("T-2026-0001", await app.TakeAsync(b, TallyModule.Slip, Day));

        // and with patterns of their own
        await app.RangesAsync(b, r => r.SaveAsync(TallyModule.Slip, new NumberRangeInput("B-{YY}-{NNN}")));
        Assert.Equal("B-26-002", await app.TakeAsync(b, TallyModule.Slip, Day));
        Assert.Equal("T-2026-0003", await app.TakeAsync(a, TallyModule.Slip, Day));
    }

    [DatabaseFact]
    public async Task A_number_that_is_already_in_use_is_skipped()
    {
        var company = NumbersFactory.NewCompany();
        var actor = TestActors.Admin(company);
        UsedNumbers.Add(company, TallyModule.Plain, "P-00001", "P-00002", "P-00004");

        Assert.Equal("P-00003", await app.AsAsync(actor, sp => sp.GetRequiredService<INumbers>().PeekAsync(TallyModule.Plain, Day)));
        Assert.Equal("P-00003", await app.TakeAsync(actor, TallyModule.Plain, Day));
        Assert.Equal("P-00005", await app.TakeAsync(actor, TallyModule.Plain, Day));

        // a range without a usage never skips
        Assert.Equal("M-2606-001", await app.TakeAsync(actor, TallyModule.Monthly, Day));
    }

    [DatabaseFact]
    public async Task A_range_goes_back_only_over_numbers_nobody_carries()
    {
        var company = NumbersFactory.NewCompany();
        var actor = TestActors.Person(company, KernelRights.NumbersManage);
        for (var i = 0; i < 5; i++)
        {
            await app.TakeAsync(actor, TallyModule.Plain, Day);
        }

        // P-00004 is on a record, P-00005 was taken by a record that is gone without a trace
        UsedNumbers.Add(company, TallyModule.Plain, "P-00004");
        var back = await app.RangesAsync(actor, r => r.SetNextAsync(TallyModule.Plain, 5));
        Assert.Equal(("P-00005", 5L), (back.Next, back.NextCounter));

        var refused = await Assert.ThrowsAsync<BizException>(() => app.RangesAsync(actor, r => r.SetNextAsync(TallyModule.Plain, 3)));
        Assert.Equal(("numbers_back", "numbers.Error.BackInUse", "Next"), (refused.Code, refused.TextKey, refused.Field));

        // forward always, back at most 5000
        Assert.Equal("P-06000", (await app.RangesAsync(actor, r => r.SetNextAsync(TallyModule.Plain, 6000))).Next);
        Assert.Equal("numbers.Error.BackTooFar", (await Assert.ThrowsAsync<BizException>(() => app.RangesAsync(actor, r => r.SetNextAsync(TallyModule.Plain, 500)))).TextKey);
        Assert.Equal("P-06000", await app.TakeAsync(actor, TallyModule.Plain, Day));

        // without a usage: forward yes, back never
        Assert.Equal("M-2606-010", (await app.RangesAsync(actor, r => r.SetNextAsync(TallyModule.Monthly, 10))).Next);
        Assert.Equal("numbers.Error.BackUnknown", (await Assert.ThrowsAsync<BizException>(() => app.RangesAsync(actor, r => r.SetNextAsync(TallyModule.Monthly, 9)))).TextKey);
        Assert.Equal("invalid", (await Assert.ThrowsAsync<BizException>(() => app.RangesAsync(actor, r => r.SetNextAsync(TallyModule.Monthly, 0)))).Code);

        // without the right: nothing
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() =>
            app.RangesAsync(TestActors.Person(company), r => r.SetNextAsync(TallyModule.Plain, 9000)))).Code);
    }

    [DatabaseFact]
    public async Task A_pattern_without_a_counter_or_with_an_unknown_placeholder_is_refused()
    {
        var actor = TestActors.Person(NumbersFactory.NewCompany(), KernelRights.NumbersManage);

        foreach (var (pattern, key) in new[]
                 {
                     ("RE-{YYYY}", "numbers.pattern.counter"),
                     ("RE-{NNN}-{NN}", "numbers.pattern.counter"),
                     ("RE-{XX}-{NNNN}", "numbers.pattern.unknown"),
                     ("  ", "numbers.pattern.empty"),
                     ("RE-" + new string('X', 35) + "-{NNN}", "numbers.pattern.tooLong"),
                 })
        {
            var refused = await Assert.ThrowsAsync<BizException>(() => app.RangesAsync(actor, r => r.SaveAsync(TallyModule.Slip, new NumberRangeInput(pattern))));
            Assert.Equal(("invalid", key, "Pattern"), (refused.Code, refused.TextKey, refused.Field));
        }

        // the German placeholders of earlier versions still count
        var saved = await app.RangesAsync(actor, r => r.SaveAsync(TallyModule.Slip, new NumberRangeInput("RE-{JJJJ}-{NNNN}")));
        Assert.Equal(("RE-{JJJJ}-{NNNN}", "RE-2026-0001", false), (saved.Pattern, saved.Next, saved.IsDefault));
    }

    [Fact]
    public void The_four_problems_of_a_pattern_say_what_NumberPattern_says_in_both_languages()
    {
        Assert.Equal(NumberPattern.Texts.Keys.Order(StringComparer.Ordinal), NumberRangeService.ProblemKeys.Keys.Order(StringComparer.Ordinal));
        foreach (var (problem, key) in NumberRangeService.ProblemKeys)
        {
            Assert.StartsWith("numbers.", key, StringComparison.Ordinal);
            Assert.Equal(NumberPattern.Texts[problem].De, TextCatalog.Find(key, "de"));
            Assert.Equal(NumberPattern.Texts[problem].En, TextCatalog.Find(key, "en"));
        }

        Assert.Null(NumberRangeService.ProblemOf("RE-{YYYY}-{NNNN}"));
        Assert.Equal("numbers.pattern.unknown", NumberRangeService.ProblemOf("RE-{Q}-{NNNN}"));
    }

    [DatabaseFact]
    public async Task A_company_lists_its_ranges_with_pattern_and_next_number_and_can_go_back_to_the_default()
    {
        var actor = TestActors.Person(NumbersFactory.NewCompany(), KernelRights.NumbersManage);
        await app.TakeAsync(actor, TallyModule.Slip, Day);

        var list = await app.RangesAsync(actor, r => r.ListAsync());
        // the sample module (on in the tests) brings the range of its document type sample.note (V-05)
        Assert.Equal([NumbersFactory.KernelRange, TallyModule.Slip, TallyModule.Monthly, TallyModule.Plain], ProductModules.Without(list.Select(r => r.Key)).Where(k => !k.StartsWith("sample.", StringComparison.Ordinal)));
        var slip = list.Single(r => r.Key == TallyModule.Slip);
        Assert.Equal(("T-{YYYY}-{NNNN}", true, "T-2026-0002", 2L, (long?)null, "tally"), (slip.Pattern, slip.IsDefault, slip.Next, slip.NextCounter, slip.Revision, slip.ModuleId));
        Assert.Equal(("kernel", "Kern"), (list[0].ModuleId, list[0].ModuleName));

        // an own pattern without a year: its counter of no period starts at 1, unless it goes on elsewhere in the same save
        var own = await app.RangesAsync(actor, r => r.SaveAsync(TallyModule.Slip, new NumberRangeInput("S-{NNNNN}", 40)));
        Assert.Equal(("S-{NNNNN}", false, "S-00040", 1L), (own.Pattern, own.IsDefault, own.Next, own.Revision));
        var example = await app.RangesAsync(actor, r => r.ExampleAsync(TallyModule.Slip, "S-{YYYY}-{NNN}"));
        Assert.Equal(new NumberExampleDto("S-2026-002", null, true), example);
        Assert.Equal("Das Muster braucht genau einen Z\u00e4hler, zum Beispiel {NNNN}.", (await app.RangesAsync(actor, r => r.ExampleAsync(TallyModule.Slip, "S-"))).Problem);

        // a stale revision is a conflict; going back to the default deletes the own pattern, the counter of the year is still there
        await Assert.ThrowsAsync<BizConflictException>(() => app.RangesAsync(actor, r => r.SaveAsync(TallyModule.Slip, new NumberRangeInput("X-{NNN}"), revision: 7)));
        var reset = await app.RangesAsync(actor, r => r.ResetPatternAsync(TallyModule.Slip, own.Revision));
        Assert.Equal(("T-{YYYY}-{NNNN}", true, "T-2026-0002"), (reset.Pattern, reset.IsDefault, reset.Next));
        await Assert.ThrowsAsync<BizConflictException>(() => app.RangesAsync(actor, r => r.SaveAsync(TallyModule.Slip, new NumberRangeInput("X-{NNN}"), revision: own.Revision)));

        // unknown ranges and readers without the right
        Assert.Null(await app.RangesAsync(actor, r => r.GetAsync("tally.nothing")));
        Assert.Equal("not_found", (await Assert.ThrowsAsync<BizException>(() => app.RangesAsync(actor, r => r.SaveAsync("tally.nothing", new NumberRangeInput("X-{NNN}"))))).Code);
        var reader = TestActors.Person(actor.CompanyId!.Value);
        Assert.Equal(4, ProductModules.Without((await app.RangesAsync(reader, r => r.ListAsync())).Select(r => r.Key)).Count(k => !k.StartsWith("sample.", StringComparison.Ordinal)));
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => app.RangesAsync(reader, r => r.SaveAsync(TallyModule.Slip, new NumberRangeInput("X-{NNN}"))))).Code);
        Assert.Equal("no_company", (await Assert.ThrowsAsync<BizException>(() => app.RangesAsync(TestActors.Nobody, r => r.ListAsync()))).Code);
    }
}
