using MatBiz.Contracts.Lists;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Http;

namespace MatBiz.Tests.Lists;

/// <summary>Reading a list request from an address (K-12): what the list offers counts, everything else is dropped.</summary>
public sealed class ListRequestsTests
{
    private static readonly ListDefinitionDto Notes = new(
        "sample.notes",
        "Notizen",
        HasSearch: true,
        [new FilterDefinitionDto("text", "Text", [new FilterOptionDto("with", "Mit Text"), new FilterOptionDto("without", "Ohne Text")])],
        [new SortDefinitionDto("title", "Titel"), new SortDefinitionDto("updated", "Zuletzt ge\u00e4ndert")],
        "title",
        DefaultDescending: false,
        [new ColumnDefinitionDto("title", "Titel", Fixed: true), new ColumnDefinitionDto("body", "Text"), new ColumnDefinitionDto("created", "Angelegt", Visible: false)],
        20);

    [Fact]
    public void Search_sort_direction_page_and_filters_are_read()
    {
        var request = Read("?q=+Kabel+&sort=updated&dir=desc&page=3&text=with&view=all");

        Assert.Equal("Kabel", request.Search);
        Assert.Equal("updated", request.Sort);
        Assert.True(request.Descending);
        Assert.Equal(3, request.Page);
        Assert.Equal("with", Assert.Single(request.Filters).Value);
        Assert.Null(request.PageSize);
        Assert.Null(request.View);
        Assert.True(request.Stated);
        Assert.False(Read("?dir=asc").Descending);
    }

    [Fact]
    public void An_unknown_sort_falls_back_to_the_default()
    {
        var request = Read("?sort=price&dir=sideways");

        Assert.Null(request.Sort);
        Assert.Null(request.Descending);
        Assert.Equal("title", ListAddress.SortOf(request, Notes));
        Assert.False(ListAddress.DescendingOf(request, Notes));
        Assert.True(request.Stated);
    }

    [Fact]
    public void What_the_list_does_not_offer_is_dropped()
    {
        var request = Read("?text=maybe&color=red&page=-2&cols=body,price,body");

        Assert.Empty(request.Filters);
        Assert.Equal(1, request.Page);
        Assert.Equal(["title", "body"], request.Columns!);
    }

    [Fact]
    public void An_empty_address_says_nothing()
    {
        var request = Read(string.Empty);

        Assert.False(request.Stated);
        Assert.Null(request.Search);
        Assert.Null(request.Columns);
        Assert.Equal(["title", "body"], ListAddress.ColumnsOf(request, Notes));
        Assert.False(Read("?foo=bar").Stated);
        Assert.True(Read("?text=").Stated);
    }

    [Fact]
    public void The_page_size_counts_for_the_api_only_and_at_most_200()
    {
        Assert.Null(Read("?pageSize=50").PageSize);
        Assert.Equal(50, Read("?pageSize=50", pageSize: true).PageSize);
        Assert.Equal(200, Read("?pageSize=5000", pageSize: true).PageSize);
    }

    [Fact]
    public void A_view_is_named_by_its_id()
    {
        var id = Guid.NewGuid();
        Assert.Equal(id, Read("?view=" + id).View);
        Assert.Null(Read("?view=nonsense").View);
    }

    private static ListRequest Read(string query, bool pageSize = false)
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString(query);
        return ListRequests.Read(context.Request, Notes, pageSize);
    }
}
