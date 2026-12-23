using System.Globalization;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatBiz.Payments.Data;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Payments.Business;

/// <summary>The list of dunning letters.</summary>
public static class DunningNoticeList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "payments.dunningNotices";

    /// <summary>The filter of the mail (<c>mail</c>): a <see cref="DunningMailState"/>.</summary>
    public const string MailFilter = "mail";

    /// <summary>The name of the filter by contact.</summary>
    public const string ContactFilter = DocumentLists.ContactFilter;

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The definition in <paramref name="language"/>; <paramref name="contact"/> is the one the filter names, if any.</summary>
    internal static ListDefinitionDto Definition(string language, (Guid Id, string Name)? contact) => Business.ContactFilter.With(Spec(true, null).Describe(language), language, contact);

    /// <summary>What a request does to the letters.</summary>
    /// <param name="names">Whether the search and the sort look at the names of contacts.</param>
    /// <param name="contact">The contact the request names.</param>
    internal static ListSpec<DunningNotice> Spec(bool names, string? contact) => new()
    {
        Id = Id,
        Title = "payments.Notices.Title",
        PageSize = PageSize,
        Search = (notices, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return names
                ? notices.Where(n => EF.Functions.ILike(n.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(n.ContactName!, pattern, SqlLike.Escape))
                : notices.Where(n => EF.Functions.ILike(n.Number, pattern, SqlLike.Escape));
        },
        Filters =
        [
            new FilterSpec<DunningNotice>(MailFilter, "payments.Column.Mail", [.. Enum.GetValues<DunningMailState>().Select(s => new FilterOptionDto(s.ToString(), "payments.Mail." + s))], (notices, value) =>
                Enum.TryParse<DunningMailState>(value, out var state) ? notices.Where(n => n.MailState == state) : notices),
            Business.ContactFilter.Spec<DunningNotice>(contact, id => n => n.ContactAppId == id),
        ],
        Sorts =
        [
            SortSpec<DunningNotice>.By("date", "payments.Payments.Sort.Date", n => n.NoticeDate),
            SortSpec<DunningNotice>.By("number", "payments.Column.Number", n => n.Number),
            SortSpec<DunningNotice>.By("contact", "payments.Column.Contact", n => names ? n.ContactName : null),
            SortSpec<DunningNotice>.By("total", "payments.Column.Total", n => n.Total),
        ],
        DefaultSort = "date",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("number", "payments.Column.Number", Fixed: true),
            new ColumnSpec("contact", "payments.Column.Contact"),
            new ColumnSpec("date", "payments.Column.Date"),
            new ColumnSpec("level", "payments.Column.Level"),
            new ColumnSpec("payUntil", "payments.Column.PayUntil", Visible: false),
            new ColumnSpec("total", "payments.Column.Total", Numeric: true),
            new ColumnSpec("mail", "payments.Column.Mail"),
        ],
    };
}

/// <summary>Letters as a kind of record (K-13): found by their number, with the rights to read payments and invoices; the contact only with the right for it.</summary>
internal sealed class NoticeSource(IBizHost host, DunningService dunning) : IRecordSource
{
    public string RecordType => PaymentsNames.NoticeRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => dunning.MayRead && await dunning.FindAsync(id, ct) is { } notice ? Summary(notice) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        dunning.MayRead && !string.IsNullOrWhiteSpace(text) ? [.. (await dunning.SearchAsync(text, max, ct)).Select(Summary)] : [];

    private RecordSummaryDto Summary(DunningNoticeDto notice) => new(
        new RecordRef(RecordType, notice.Id),
        notice.LevelName + " " + notice.Number,
        string.Join(" \u00b7 ", new[] { PaymentText.Day(notice.Date, host.Actor.Language), notice.ContactName }.Where(p => !string.IsNullOrWhiteSpace(p))),
        PaymentsModule.NoticeIcon);
}

/// <summary>
/// "Zu erledigen" (K-17): the dunning run is due, one point with the number of invoices (no names, no amounts) until none is due any more.
/// </summary>
internal sealed class DunningTodoSource(DunningService dunning) : ITodoSource
{
    /// <summary>The kind of the point.</summary>
    public const string Kind = "dunning.due";

    /// <summary>Its key.</summary>
    public const string Key = "payments.dunning.due";

    public string Module => ModuleIds.Payments;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var count = await dunning.DueAsync(ct);
        if (count > 0)
        {
            await sink.RaiseAsync(
                new TodoSignal(Key, Module, Kind, count == 1 ? "payments.Todo.Dunning.One" : "payments.Todo.Dunning")
                {
                    Args = [count.ToString(CultureInfo.InvariantCulture)],
                    ActionKey = "payments.Todo.Dunning.Open",
                    ActionHref = PaymentsModule.DunningPages,
                    Icon = PaymentsModule.NoticeIcon,
                    Severity = TodoSeverity.Warn,
                    Permission = PaymentsModule.Dunning,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, count > 0 ? [Key] : [], ct);
    }
}

/// <summary>What became of the mail of a letter (<see cref="DunningLetters.SettleAsync(MailEvent, bool, CancellationToken)"/>); every other mail is not ours.</summary>
internal sealed class NoticeMailHandler(DunningLetters letters) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return letters.SettleAsync(envelope.DataAs<MailEvent>(), envelope.Type == MailEvents.Sent, ct);
    }
}

/// <summary>Which numbers of the range are on a letter already (another pattern brought them).</summary>
internal sealed class NoticeNumbers(PaymentsDbContext db) : INumberUsage
{
    public string Range => PaymentsModule.NoticeRange;

    public Task<bool> AnyInUseAsync(IReadOnlyList<string> numbers, CancellationToken ct) =>
        db.DunningNotice.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(n => numbers.Contains(n.Number), ct);
}
