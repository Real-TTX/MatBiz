using System.Globalization;
using MatBill.Domain.Billing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Subscriptions.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Subscriptions.Business;

/// <summary>The list of subscriptions: its search, filters, sorts and columns. The fixed views of the page are values of <see cref="StatusFilter"/>.</summary>
public static class SubscriptionList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "subscriptions.subscriptions";

    /// <summary>The filter of the state (<c>status</c>).</summary>
    public const string StatusFilter = "status";

    /// <summary>The filter of the interval (<c>interval</c>).</summary>
    public const string IntervalFilter = "interval";

    /// <summary>The filter by contact.</summary>
    public const string ContactFilter = DocumentLists.ContactFilter;

    /// <summary>It makes invoices.</summary>
    public const string Active = "active";

    /// <summary>Its last run made no invoice.</summary>
    public const string Failed = "failed";

    /// <summary>It waits for its start or is paused.</summary>
    public const string Paused = "paused";

    /// <summary>It is over.</summary>
    public const string Ended = "ended";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The values of <see cref="StatusFilter"/>.</summary>
    public static IReadOnlyList<string> Statuses { get; } = [Active, Failed, Paused, Ended];

    /// <summary>The definition in <paramref name="language"/>; <paramref name="contact"/> is the one the filter names, if any.</summary>
    internal static ListDefinitionDto Definition(string language, (Guid Id, string Name)? contact)
    {
        var definition = Spec([], null).Describe(language);
        return definition with
        {
            Filters =
            [
                .. definition.Filters.Where(f => f.Name != ContactFilter),
                new FilterDefinitionDto(ContactFilter, Text.In(language, "subscriptions.Filter.Contact"), contact is { } c ? [new FilterOptionDto(c.Id.ToString("D"), c.Name)] : []) { AnyValue = true },
            ],
        };
    }

    /// <summary>What a request does.</summary>
    /// <param name="named">The contacts whose name the search found.</param>
    /// <param name="contact">The contact the request names.</param>
    internal static ListSpec<Subscription> Spec(IReadOnlyList<Guid> named, string? contact) => new()
    {
        Id = Id,
        Title = "subscriptions.Title",
        PageSize = PageSize,
        Search = (all, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return all.Where(s => EF.Functions.ILike(s.Name, pattern, SqlLike.Escape) || EF.Functions.ILike(s.ContractNumber!, pattern, SqlLike.Escape) || named.Contains(s.ContactAppId));
        },
        Filters =
        [
            new FilterSpec<Subscription>(StatusFilter, "subscriptions.Filter.Status", [.. Statuses.Select(s => new FilterOptionDto(s, "subscriptions.Filter.Status." + s))], (all, status) => status switch
            {
                Active => all.Where(s => s.Status == SubscriptionStatus.Active),
                Failed => all.Where(s => s.Status == SubscriptionStatus.Active && s.LastError != null),
                Paused => all.Where(s => s.Status == SubscriptionStatus.Paused),
                Ended => all.Where(s => s.Status == SubscriptionStatus.Ended),
                _ => all,
            }),
            new FilterSpec<Subscription>(
                IntervalFilter,
                "subscriptions.Filter.Interval",
                [.. Enum.GetValues<RecurrenceInterval>().Select(i => new FilterOptionDto(i.ToString(), "subscriptions.Interval." + i))],
                (all, value) => Enum.TryParse<RecurrenceInterval>(value, out var interval) ? all.Where(s => s.Interval == interval) : all),
            new FilterSpec<Subscription>(ContactFilter, "subscriptions.Filter.Contact", contact is null ? [] : [new FilterOptionDto(contact, "subscriptions.Filter.Contact")], (all, value) =>
            {
                var id = Guid.TryParse(value, CultureInfo.InvariantCulture, out var known) ? known : Guid.Empty;
                return all.Where(s => s.ContactAppId == id);
            }),
        ],
        Sorts =
        [
            // what has no date comes last, whichever way
            new SortSpec<Subscription>("next", "subscriptions.Sort.Next", (all, descending) => descending
                ? all.OrderBy(s => s.NextRunDate == null).ThenByDescending(s => s.NextRunDate)
                : all.OrderBy(s => s.NextRunDate == null).ThenBy(s => s.NextRunDate)),
            SortSpec<Subscription>.By("name", "subscriptions.Sort.Name", s => s.Name),
            SortSpec<Subscription>.By("amount", "subscriptions.Sort.Amount", s => s.GrossAmount),
        ],
        DefaultSort = "next",
        Columns =
        [
            new ColumnSpec("name", "subscriptions.Column.Name", Fixed: true),
            new ColumnSpec("contact", "subscriptions.Column.Contact"),
            new ColumnSpec("interval", "subscriptions.Column.Interval"),
            new ColumnSpec("next", "subscriptions.Column.Next"),
            new ColumnSpec("amount", "subscriptions.Column.Amount", Numeric: true),
            new ColumnSpec("state", "subscriptions.Column.State"),
        ],
    };
}
