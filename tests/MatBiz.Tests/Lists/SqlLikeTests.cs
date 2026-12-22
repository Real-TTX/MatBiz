using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Lists;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Lists;

/// <summary>The pattern of a search (port of generation 2's <c>SqlLike</c>): its wildcards are text, in the pattern and in PostgreSQL.</summary>
public sealed class SqlLikeTests(ListsFactory app) : IClassFixture<ListsFactory>
{
    [Theory]
    [InlineData("50%", "%50\\%%")]
    [InlineData("a_b", "%a\\_b%")]
    [InlineData(" C:\\temp ", "%C:\\\\temp%")]
    [InlineData("Kabel", "%Kabel%")]
    public void The_pattern_escapes_the_wildcards(string text, string pattern) => Assert.Equal(pattern, SqlLike.Contains(text));

    [DatabaseFact]
    public async Task Percent_and_underscore_are_searched_as_text()
    {
        var admin = TestActors.Admin(ListsFactory.NewCompany());
        var (percent, underscore, backslash) = await app.ThingsAsync(admin, async list =>
        {
            await list.AddAsync(("50% Rabatt", "a", 1), ("500 Stueck", "a", 2), ("art_nr", "a", 3), ("artXnr", "a", 4), ("C:\\temp", "a", 5), ("C:temp", "a", 6));
            return (
                await list.ListAsync(new ListRequest { Search = "50%" }),
                await list.ListAsync(new ListRequest { Search = "art_nr" }),
                await list.ListAsync(new ListRequest { Search = "C:\\temp" }));
        });

        Assert.Equal(["50% Rabatt"], percent.Items.Select(t => t.Name));
        Assert.Equal(["art_nr"], underscore.Items.Select(t => t.Name));
        Assert.Equal(["C:\\temp"], backslash.Items.Select(t => t.Name));
    }
}
