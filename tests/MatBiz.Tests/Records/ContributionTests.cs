using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Records;

/// <summary>Tabs and actions of other modules on a record (K-13): modules that are off, the order of the modules, a broken contribution, rights.</summary>
[Collection(RecordsCollection.Name)]
public sealed class ContributionTests(RecordsFactory app)
{
    private static readonly RecordRef Note = new(SampleModule.NoteType, Guid.NewGuid());

    [DatabaseFact]
    public async Task A_tab_or_action_of_a_module_that_is_off_is_not_shown()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);

        await app.WhileOffAsync(company, FindOneModule.ModuleKey, async () =>
        {
            var (tabs, actions) = await ContributionsAsync(admin, Note);
            Assert.Equal(["findtwo.parts"], tabs.Select(t => t.Key));
            Assert.Equal(["findtwo.part"], actions.Select(a => a.Key));
        });

        // without a company nothing at all
        var (none, noActions) = await ContributionsAsync(TestActors.System(null), Note);
        Assert.Empty(none);
        Assert.Empty(noActions);
    }

    [DatabaseFact]
    public async Task Contributions_come_in_the_order_of_their_modules()
    {
        var admin = TestActors.Admin(RecordsFactory.NewCompany());

        // findtwo was registered first, findone comes first by its place (10 before 20)
        var (tabs, actions) = await ContributionsAsync(admin, Note);
        Assert.Equal([FindOneModule.TabKey, "findtwo.parts"], tabs.Select(t => t.Key));
        Assert.Equal(["findone.copy", "findtwo.part"], actions.Select(a => a.Key));
        Assert.Equal(new RecordTabDto(FindOneModule.TabKey, "Dinge", "box", "/findone/Tab?id=" + Note.Id, 3), tabs[0]);
        Assert.Equal(new RecordActionDto("findone.copy", "Als Ding kopieren", "copy", "/findone/Copy?id=" + Note.Id, true, "Wirklich kopieren?", RecordTone.Primary), actions[0]);

        // another kind of record gets nothing from them
        var (other, otherActions) = await ContributionsAsync(admin, new RecordRef(FindTwoModule.Type, Note.Id));
        Assert.Empty(other);
        Assert.Empty(otherActions);

        // each contribution keeps its right: without findone's right only findtwo's
        var (personTabs, personActions) = await ContributionsAsync(TestActors.Person(admin.CompanyId!.Value), Note);
        Assert.Equal(["findtwo.parts"], personTabs.Select(t => t.Key));
        Assert.Equal(["findtwo.part"], personActions.Select(a => a.Key));
    }

    [DatabaseFact]
    public async Task A_contribution_that_fails_is_left_out()
    {
        var admin = TestActors.Admin(RecordsFactory.NewCompany());
        app.Probe.FailingContributions[FindOneModule.ModuleKey] = true;
        try
        {
            var (tabs, actions) = await ContributionsAsync(admin, Note);
            Assert.Equal(["findtwo.parts"], tabs.Select(t => t.Key));
            Assert.Equal(["findtwo.part"], actions.Select(a => a.Key));
        }
        finally
        {
            app.Probe.FailingContributions.TryRemove(FindOneModule.ModuleKey, out _);
        }
    }

    private Task<(IReadOnlyList<RecordTabDto> Tabs, IReadOnlyList<RecordActionDto> Actions)> ContributionsAsync(BizActor actor, RecordRef record) =>
        app.AsAsync(actor, async sp =>
        {
            var contributions = sp.GetRequiredService<IRecordContributions>();
            return (await contributions.TabsAsync(record), await contributions.ActionsAsync(record));
        });
}
