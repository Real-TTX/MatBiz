using System.Globalization;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Site.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Site.Business;

/// <summary>The list of construction sites: its search, filters, sorts and columns.</summary>
public static class SiteList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "site.sites";

    /// <summary>The filter of the state (<c>status</c>).</summary>
    public const string StatusFilter = "status";

    /// <summary>The value of <see cref="StatusFilter"/> for all that are not closed.</summary>
    public const string Open = "open";

    /// <summary>The filter by who runs it (<c>manager</c>).</summary>
    public const string ManagerFilter = "manager";

    /// <summary>The value of <see cref="ManagerFilter"/> for the one who asks.</summary>
    public const string Mine = "me";

    /// <summary>The filter by customer (<c>contact</c>).</summary>
    public const string ContactFilter = DocumentLists.ContactFilter;

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>What a request does.</summary>
    /// <param name="request">The request: a customer is a value of its own.</param>
    /// <param name="persons">The people to choose from.</param>
    /// <param name="me">The one who asks; null for nobody.</param>
    /// <param name="language">The language of the labels that are no keys.</param>
    internal static ListSpec<BuildingSite> Spec(ListRequest? request, IReadOnlyList<(long Id, string Name)> persons, long? me, string language)
    {
        var manager = request?.Filters.GetValueOrDefault(ManagerFilter);
        List<FilterOptionDto> people = [new FilterOptionDto(Mine, Text.In(language, "site.Filter.Manager.me")), .. persons.Select(p => new FilterOptionDto(p.Id.ToString(CultureInfo.InvariantCulture), p.Name))];
        if (!string.IsNullOrEmpty(manager) && people.TrueForAll(p => p.Value != manager))
        {
            people.Add(new FilterOptionDto(manager, Text.In(language, "site.Filter.Unknown")));
        }

        return new ListSpec<BuildingSite>
        {
            Id = Id,
            Title = "site.Sites.Title",
            PageSize = PageSize,
            Search = (all, text) =>
            {
                var pattern = SqlLike.Contains(text);
                return all.Where(s => EF.Functions.ILike(s.Name, pattern, SqlLike.Escape) || EF.Functions.ILike(s.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(s.ContactName!, pattern, SqlLike.Escape)
                    || EF.Functions.ILike(s.City!, pattern, SqlLike.Escape) || EF.Functions.ILike(s.Street!, pattern, SqlLike.Escape));
            },
            Filters =
            [
                new FilterSpec<BuildingSite>(
                    StatusFilter,
                    "site.Filter.Status",
                    [new FilterOptionDto(Open, "site.Filter.Status.open"), .. Enum.GetValues<SiteStatus>().Select(s => new FilterOptionDto(s.ToString(), "site.Status." + s))],
                    (all, value) => value == Open ? all.Where(s => s.Status != SiteStatus.Closed)
                        : Enum.TryParse<SiteStatus>(value, out var status) ? all.Where(s => s.Status == status) : all.Where(s => false)),
                new FilterSpec<BuildingSite>(ManagerFilter, Text.In(language, "site.Filter.Manager"), people, (all, value) =>
                {
                    var person = value == Mine ? me : long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
                    return person is null ? all.Where(s => false) : all.Where(s => s.ManagerId == person);
                }) { Literal = true },
                Any<BuildingSite>(ContactFilter, "site.Filter.Contact", request?.Filters.GetValueOrDefault(ContactFilter), (all, id) => all.Where(s => s.ContactId == id)),
            ],
            Sorts =
            [
                SortSpec<BuildingSite>.By("number", "site.Sort.Number", s => s.Number),
                SortSpec<BuildingSite>.By("name", "site.Sort.Name", s => s.Name),
                SortSpec<BuildingSite>.By("contact", "site.Sort.Contact", s => s.ContactName),

                // what has no day comes last, whichever way
                new SortSpec<BuildingSite>("start", "site.Sort.Start", (all, descending) => descending
                    ? all.OrderBy(s => s.StartDate == null).ThenByDescending(s => s.StartDate)
                    : all.OrderBy(s => s.StartDate == null).ThenBy(s => s.StartDate)),
            ],
            DefaultSort = "number",
            DefaultDescending = true,
            Columns =
            [
                new ColumnSpec("name", "site.Column.Site", Fixed: true),
                new ColumnSpec("contact", "site.Column.Contact"),
                new ColumnSpec("status", "site.Column.Status"),
                new ColumnSpec("progress", "site.Column.Progress"),
                new ColumnSpec("billed", "site.Column.Billed", Numeric: true),
                new ColumnSpec("next", "site.Column.Next"),
            ],
        };
    }

    /// <summary>
    /// A filter by a record of another list: what the address names counts, also when nobody knows it. An option that is not offered would be ignored, and a site that is not found must
    /// never become all of them.
    /// </summary>
    internal static FilterSpec<T> Any<T>(string name, string label, string? asked, Func<IQueryable<T>, Guid, IQueryable<T>> apply) =>
        new(name, label, asked is null ? [] : [new FilterOptionDto(asked, label)], (all, value) => apply(all, Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) ? id : Guid.Empty));

    /// <summary>The definition with the name of the record the address names.</summary>
    internal static ListDefinitionDto Named(ListDefinitionDto definition, string language, string filter, string label, FilterOptionDto? named) => definition with
    {
        Filters = [.. definition.Filters.Where(f => f.Name != filter), new FilterDefinitionDto(filter, Text.In(language, label), named is null ? [] : [named]) { AnyValue = true }],
    };

    /// <summary>The definition with the name of the customer the address names.</summary>
    internal static ListDefinitionDto Named(ListDefinitionDto definition, string language, ContactRef? contact) =>
        Named(definition, language, ContactFilter, "site.Filter.Contact", contact is null ? null : new FilterOptionDto(contact.AppId.ToString("D"), contact.Name));
}

/// <summary>The list of sheets of measurements.</summary>
public static class MeasurementList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "site.measurements";

    /// <summary>The filter of the state (<c>status</c>).</summary>
    public const string StatusFilter = "status";

    /// <summary>The filter by site (<c>site</c>).</summary>
    public const string SiteFilter = "site";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>What a request does.</summary>
    internal static ListSpec<Measurement> Spec(ListRequest? request) => new()
    {
        Id = Id,
        Title = "site.Measurements.Title",
        PageSize = PageSize,
        Search = (all, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return all.Where(m => EF.Functions.ILike(m.Title, pattern, SqlLike.Escape) || EF.Functions.ILike(m.Site!.Name, pattern, SqlLike.Escape) || EF.Functions.ILike(m.Site!.Number, pattern, SqlLike.Escape));
        },
        Filters =
        [
            new FilterSpec<Measurement>(
                StatusFilter,
                "site.Filter.Status",
                [.. Enum.GetValues<MeasurementStatus>().Select(s => new FilterOptionDto(s.ToString(), "site.SheetStatus." + s))],
                (all, value) => Enum.TryParse<MeasurementStatus>(value, out var status) ? all.Where(m => m.Status == status) : all.Where(m => false)),
            SiteList.Any<Measurement>(SiteFilter, "site.Filter.Site", request?.Filters.GetValueOrDefault(SiteFilter), (all, id) => all.Where(m => m.Site!.AppId == id)),
        ],
        Sorts =
        [
            SortSpec<Measurement>.By("date", "site.Sort.Date", m => m.MeasureDate),
            SortSpec<Measurement>.By("title", "site.Sort.Title", m => m.Title),
        ],
        DefaultSort = "date",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("title", "site.Column.Sheet", Fixed: true),
            new ColumnSpec("site", "site.Column.Site"),
            new ColumnSpec("date", "site.Column.Date"),
            new ColumnSpec("person", "site.Column.Person"),
            new ColumnSpec("lines", "site.Column.Lines", Numeric: true),
            new ColumnSpec("status", "site.Column.Status"),
        ],
    };

    /// <summary>The definition with the name of the site the address names.</summary>
    internal static ListDefinitionDto Named(ListDefinitionDto definition, string language, Guid? id, string? name) =>
        SiteList.Named(definition, language, SiteFilter, "site.Filter.Site", id is { } site && name is not null ? new FilterOptionDto(site.ToString("D"), name) : null);
}
