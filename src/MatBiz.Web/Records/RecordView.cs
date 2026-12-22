using MatBiz.Contracts.Records;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Records;

/// <summary>The tab bar of a record (<c>_RecordTabs</c>): the module's own tabs and those of other modules, the active one marked.</summary>
/// <param name="Label">Names the bar for screen readers.</param>
/// <param name="Tabs">The tabs, the record's own first.</param>
/// <param name="Active">The key of the tab of this page.</param>
public sealed record RecordTabsModel(string Label, IReadOnlyList<RecordTabDto> Tabs, string? Active);

/// <summary>The head of a page that another module adds to a record (<c>_RecordHead</c>): the record's title and its tab bar.</summary>
/// <param name="Record">The record in short (<see cref="IRecordLinks.FindAsync"/>).</param>
/// <param name="TypeLabel">The name of its kind.</param>
/// <param name="Tabs">Its tab bar: its page first, then the tabs of the modules that are on.</param>
public sealed record RecordHeadModel(RecordSummaryDto Record, string TypeLabel, RecordTabsModel Tabs);

/// <summary>
/// What the pages of a record draw with the contributions of other modules (K-13): the tab bar on the record's own page
/// (<see cref="TabsAsync"/>) and the head of a page a module adds as a tab (<see cref="HeadAsync"/>).
/// </summary>
public static class RecordView
{
    /// <summary>The key of the tab that is the record's own page in the head of a contributed tab.</summary>
    public const string RecordKey = "record";

    /// <summary>The tab bar of <paramref name="record"/>: <paramref name="own"/> (the module's own tabs, its page first), then those of other modules.</summary>
    public static async Task<RecordTabsModel> TabsAsync(
        IRecordContributions contributions,
        RecordRef record,
        IReadOnlyList<RecordTabDto> own,
        string? active,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        ArgumentNullException.ThrowIfNull(own);
        var added = await contributions.TabsAsync(record, ct);
        return new RecordTabsModel(Text.T("records.Tabs.Label"), [.. own, .. added], active);
    }

    /// <summary>
    /// The head of the page of the tab <paramref name="active"/> on <paramref name="record"/>: null when the record is not there for the one who
    /// acts (unknown kind, module off, no right, another company): the page answers 404.
    /// </summary>
    public static async Task<RecordHeadModel?> HeadAsync(
        IRecordLinks links,
        IRecordContributions contributions,
        RecordRef record,
        string active,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(record);
        if (await links.FindAsync(record, ct) is not { } found || links.TypeOf(record.Type) is not { } type)
        {
            return null;
        }

        var page = new RecordTabDto(RecordKey, type.Label, type.Icon, found.Href ?? links.HrefOf(record) ?? string.Empty);
        return new RecordHeadModel(found, type.Label, await TabsAsync(contributions, record, [page], active, ct));
    }
}
