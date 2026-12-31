using System.Text.Json;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Numbers;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Editions;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Numbers;

/// <summary>The step of an edition for its section <c>numbers</c> (K-06 runs it).</summary>
[Collection(NumbersCollection.Name)]
public sealed class NumberEditionStepTests(NumbersFactory app)
{
    [DatabaseFact]
    public async Task An_edition_sets_a_pattern_only_where_the_company_has_none()
    {
        var actor = TestActors.Person(NumbersFactory.NewCompany(), KernelRights.NumbersManage);
        await app.RangesAsync(actor, r => r.SaveAsync(TallyModule.Slip, new NumberRangeInput("OWN-{NNNN}")));
        using var edition = JsonDocument.Parse("""
            {
              "tally.slip": "ED-{YYYY}-{NNNN}",
              "tally.plain": "PL-{NNNNNN}",
              "tally.monthly": "BAD-{X}-{NNN}",
              "invoicing.unknown": "RE-{NNNN}"
            }
            """);
        var section = edition.RootElement;

        var preview = await StepAsync(actor, step => step.PreviewAsync(section, CancellationToken.None));
        Assert.Equal(
            [
                (EditionChangeKind.Keep, "tally.slip"),
                (EditionChangeKind.Set, "tally.plain"),
                (EditionChangeKind.Unavailable, "tally.monthly"),
                (EditionChangeKind.Unavailable, "invoicing.unknown"),
            ],
            preview.Select(c => (c.Kind, c.Key)));
        Assert.All(preview, c => Assert.Equal("numbers", c.Section));
        Assert.Equal("OWN-{NNNN}", preview[0].Value);
        Assert.Equal(("Muster", "PL-{NNNNNN}"), (preview[1].Label, preview[1].Value));

        await StepAsync(actor, async step =>
        {
            await step.ApplyAsync(section, CancellationToken.None);
            return true;
        });
        var after = await app.RangesAsync(actor, r => r.ListAsync());
        Assert.Equal(("OWN-{NNNN}", "PL-{NNNNNN}", "M-{YY}{MM}-{NNN}"), (Pattern(after, TallyModule.Slip), Pattern(after, TallyModule.Plain), Pattern(after, TallyModule.Monthly)));
        Assert.Equal(1L, after.Single(r => r.Key == TallyModule.Plain).Revision);

        // twice changes nothing: the pattern of the edition is the company's own now
        var again = await StepAsync(actor, step => step.PreviewAsync(section, CancellationToken.None));
        Assert.Equal(EditionChangeKind.Skip, again.Single(c => c.Key == TallyModule.Plain).Kind);
        await StepAsync(actor, async step =>
        {
            await step.ApplyAsync(section, CancellationToken.None);
            return true;
        });
        var twice = await app.RangesAsync(actor, r => r.ListAsync());
        Assert.Equal(after, twice);
    }

    private static string Pattern(IReadOnlyList<NumberRangeDto> ranges, string key) => ranges.Single(r => r.Key == key).Pattern;

    private Task<T> StepAsync<T>(Kernel.Hosting.BizActor actor, Func<IEditionStep, Task<T>> action) =>
        app.AsAsync(actor, sp => action(sp.GetServices<IEditionStep>().Single(s => s.Section == "numbers")));
}
