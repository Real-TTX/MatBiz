using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Lists;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Lists;

/// <summary>The list toolkit in the database (K-12, port of generation 2's <c>ListBuilder</c> tests): a test entity against PostgreSQL.</summary>
public sealed class ListRunnerTests(ListsFactory app) : IClassFixture<ListsFactory>
{
    [DatabaseFact]
    public async Task Search_filters_and_sort_combine()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        var page = await app.ThingsAsync(admin, async list =>
        {
            await list.AddAsync(("Kabel rot", "a", 5), ("Kabel blau", "a", 9), ("Kabel gelb", "b", 1), ("Stecker", "a", 7));
            return await list.ListAsync(new ListRequest
            {
                Search = "kabel",
                Filters = new Dictionary<string, string> { ["kind"] = "a" },
                Sort = "amount",
                Descending = true,
            });
        });

        Assert.Equal(["Kabel blau", "Kabel rot"], page.Items.Select(t => t.Name));
        Assert.Equal((4, 2, 1), (page.Total, page.Matching, page.Page));
    }

    [DatabaseFact]
    public async Task A_filter_value_the_list_does_not_offer_is_ignored()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        var page = await app.ThingsAsync(admin, async list =>
        {
            await list.AddAsync(("Eins", "a", 1), ("Zwei", "b", 2), ("Drei", "c", 3));
            return await list.ListAsync(new ListRequest { Filters = new Dictionary<string, string> { ["kind"] = "c", ["unknown"] = "x" } });
        });

        // "c" is no option of "kind", "unknown" no filter of the list: all three, by name
        Assert.Equal(["Drei", "Eins", "Zwei"], page.Items.Select(t => t.Name));
        Assert.Equal(3, page.Matching);
    }

    [DatabaseFact]
    public async Task A_page_behind_the_end_becomes_the_last_page()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        var page = await app.ThingsAsync(admin, async list =>
        {
            await list.AddAsync([.. Enumerable.Range(1, 25).Select(i => ($"Ding {i:00}", "a", i))]);
            return await list.ListAsync(new ListRequest { Page = 9 });
        });

        Assert.Equal(2, page.Page);
        Assert.Equal(ListSpec<object>.DefaultPageSize, page.PageSize);
        Assert.Equal(["Ding 21", "Ding 22", "Ding 23", "Ding 24", "Ding 25"], page.Items.Select(t => t.Name));
        Assert.Equal(2, page.Pages);
    }

    [DatabaseFact]
    public async Task The_page_size_is_capped_at_200()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        var page = await app.ThingsAsync(admin, async list =>
        {
            await list.AddAsync([.. Enumerable.Range(1, 205).Select(i => ($"Ding {i:000}", "a", i))]);
            return await list.ListAsync(new ListRequest { PageSize = 5000 });
        });

        Assert.Equal(200, page.PageSize);
        Assert.Equal(200, page.Items.Count);
        Assert.Equal(205, page.Total);
    }

    [DatabaseFact]
    public async Task Total_counts_all_and_matching_counts_the_filtered()
    {
        var company = ListsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        var (all, filtered, other) = await app.ThingsAsync(admin, async list =>
        {
            await list.AddAsync(("A1", "a", 1), ("A2", "a", 2), ("B1", "b", 3));
            return (
                await list.ListAsync(ListRequest.Default),
                await list.ListAsync(new ListRequest { Filters = new Dictionary<string, string> { ["kind"] = "b" } }),
                await list.ListAsync(new ListRequest { Search = "nichts" }));
        });

        Assert.Equal((3, 3), (all.Total, all.Matching));
        Assert.Equal((3, 1), (filtered.Total, filtered.Matching));
        Assert.Equal((3, 0, 1), (other.Total, other.Matching, other.Page));
        Assert.Empty(other.Items);

        // another company sees none of them
        var foreign = await app.ThingsAsync(TestActors.Admin(ListsFactory.NewCompany()), list => list.ListAsync(ListRequest.Default));
        Assert.Equal(0, foreign.Total);
    }

    [DatabaseFact]
    public async Task Custom_fields_are_filters_of_the_list()
    {
        var company = ListsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        await app.AsAsync(admin, sp => sp.GetRequiredService<CustomFieldService>().SaveAsync(
            new CustomFieldInput { RecordType = ListsFactory.ThingType, Label = "Newsletter", Type = CustomFieldType.Bool, Key = "newsletter" }));

        var (definition, yes, no) = await app.ThingsAsync(admin, async list =>
        {
            await list.AddAsync("Mit", """{"newsletter": true}""");
            await list.AddAsync("Ohne", """{"newsletter": false}""");
            await list.AddAsync("Leer", "{}");
            return (
                await list.DefinitionWithFieldsAsync(),
                await list.ListWithFieldsAsync(new ListRequest { Filters = new Dictionary<string, string> { ["cf-newsletter"] = "true" } }),
                await list.ListWithFieldsAsync(new ListRequest { Filters = new Dictionary<string, string> { ["cf-newsletter"] = "false" } }));
        });

        var filter = Assert.Single(definition.Filters, f => f.Name == "cf-newsletter");
        Assert.Equal("Newsletter", filter.Label);
        Assert.Equal(["true", "false"], filter.Options.Select(o => o.Value));
        Assert.Equal(["Mit"], yes.Items.Select(t => t.Name));
        Assert.Equal(["Leer", "Ohne"], no.Items.Select(t => t.Name));
    }

    [Fact]
    public void The_definition_describes_filters_sorts_and_columns_in_the_language()
    {
        var de = ThingList.Spec.Describe("de");
        var en = ThingList.Spec.Describe("en");

        Assert.Equal("liststest.things", de.Id);
        Assert.True(de.HasSearch);
        Assert.Equal("name", de.DefaultSort);
        Assert.Equal(["name", "amount"], de.Sorts.Select(s => s.Name));
        Assert.Equal(["name", "kind", "amount"], de.DefaultColumns);
        Assert.True(de.Columns.Single(c => c.Key == "amount").Numeric);
        Assert.Equal("Ansichten", de.Title);
        Assert.Equal("Views", en.Title);
        Assert.Equal(20, de.PageSize);
    }
}
