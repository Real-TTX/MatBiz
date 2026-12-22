using MatBiz.Contracts;
using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Audit;

/// <summary>
/// Reading the audit log of the actor's company: the page "Audit-Log" and its API (<see cref="SearchAsync"/>, with
/// <see cref="KernelRights.AuditRead"/>) and the tab "Verlauf" of a record (<see cref="HistoryAsync"/>, with the right to read the record,
/// which the module's page has checked). Another company's entries never show; an administrator without a company sees those of the whole
/// installation (sign-ins before a company is chosen). A field whose right the actor lacks (<see cref="AuditRightAttribute"/>) is left out of
/// every entry (<see cref="AuditFields"/>).
/// </summary>
public sealed class AuditTrail
{
    /// <summary>The actions of a change of data; every other one is of the kind <see cref="AuditQuery.OtherKind"/>.</summary>
    public static readonly IReadOnlyList<string> DataActions = ["created", "updated", "deleted"];

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly AuditFields _fields;

    // the context is internal, so the constructor is too: KernelServices registers a factory
    internal AuditTrail(IBizHost host, KernelDbContext db, AuditFields fields)
    {
        _host = host;
        _db = db;
        _fields = fields;
    }

    /// <summary>One page of the log of the company, newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>: the actor lacks <see cref="KernelRights.AuditRead"/>.</exception>
    public async Task<PageResult<AuditEntryDto>> SearchAsync(AuditQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!_host.Actor.Has(KernelRights.AuditRead))
        {
            throw new BizException("forbidden", "audit.Error.Forbidden");
        }

        var all = Visible();
        var matching = Filter(all, query);
        return await PageAsync(all, matching, query.Page ?? new PageQuery(), ct);
    }

    /// <summary>The entries whose main record is <paramref name="record"/> (its own changes and those of its children), newest first.</summary>
    public async Task<PageResult<AuditEntryDto>> HistoryAsync(RecordRef record, PageQuery? page = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        var entries = Of(record);
        return await PageAsync(entries, entries, page ?? new PageQuery(), ct);
    }

    /// <summary>How many entries the history of <paramref name="record"/> has (the number on the tab).</summary>
    public Task<int> CountAsync(RecordRef record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        return Of(record).CountAsync(ct);
    }

    /// <summary>The sources (modules, <c>kernel</c>) the log of the company has entries of, for the filter.</summary>
    public async Task<IReadOnlyList<string>> SourcesAsync(CancellationToken ct = default) =>
        await Visible().Select(a => a.Source).Distinct().OrderBy(s => s).ToListAsync(ct);

    /// <summary>The name of a field for people: <c>&lt;module&gt;.fields.&lt;kind&gt;.&lt;field&gt;</c> of the catalogue (<c>sample.fields.note.Title</c>), else the field.</summary>
    public static string FieldLabel(string? recordType, string field, string language)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        var dot = recordType?.IndexOf('.', StringComparison.Ordinal) ?? -1;
        if (dot <= 0)
        {
            return field;
        }

        var key = recordType![..dot] + ".fields." + recordType[(dot + 1)..] + "." + field;
        return TextCatalog.Find(key, language) ?? field;
    }

    private IQueryable<AuditLog> Of(RecordRef record) =>
        Visible().Where(a => a.RootType == record.Type && a.RootId == record.Id);

    private IQueryable<AuditLog> Visible()
    {
        var actor = _host.Actor;
        var log = _db.Set<AuditLog>().AsNoTracking();
        if (actor.CompanyId is { } company)
        {
            return log.Where(a => a.CompanyId == company);
        }

        return actor.IsAdmin ? log.Where(a => a.CompanyId == null) : log.Where(a => false);
    }

    private static IQueryable<AuditLog> Filter(IQueryable<AuditLog> log, AuditQuery query)
    {
        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            if (Guid.TryParse(search, out var id))
            {
                log = log.Where(a => a.RecordId == id || a.RootId == id || a.CorrelationId == search);
            }
            else
            {
                var like = "%" + search.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
                log = log.Where(a => EF.Functions.ILike(a.Action, like)
                    || (a.ActorName != null && EF.Functions.ILike(a.ActorName, like))
                    || (a.RecordType != null && EF.Functions.ILike(a.RecordType, like))
                    || (a.Summary != null && EF.Functions.ILike(a.Summary, like))
                    || (a.CorrelationId != null && EF.Functions.ILike(a.CorrelationId, like)));
            }
        }

        if (query.Source is { Length: > 0 } source)
        {
            log = log.Where(a => a.Source == source);
        }

        if (query.Kind is { Length: > 0 } kind)
        {
            var data = DataActions.ToList();
            log = kind == AuditQuery.OtherKind ? log.Where(a => !data.Contains(a.Action)) : log.Where(a => a.Action == kind);
        }

        if (query.FromUtc is { } from)
        {
            var at = from.UtcDateTime;
            log = log.Where(a => a.OccurredDate >= at);
        }

        if (query.ToUtc is { } to)
        {
            var at = to.UtcDateTime;
            log = log.Where(a => a.OccurredDate < at);
        }

        return log;
    }

    private async Task<PageResult<AuditEntryDto>> PageAsync(IQueryable<AuditLog> all, IQueryable<AuditLog> matching, PageQuery page, CancellationToken ct)
    {
        var q = page.Normalized();
        var total = await all.CountAsync(ct);
        var count = ReferenceEquals(all, matching) ? total : await matching.CountAsync(ct);
        var rows = await matching.OrderByDescending(a => a.Id).Skip(q.Skip).Take(q.PageSize).ToListAsync(ct);
        return new PageResult<AuditEntryDto>([.. rows.Select(r => ToDto(r, _host.Actor))], total, count, q.Page, q.PageSize);
    }

    private AuditEntryDto ToDto(AuditLog row, BizActor actor) => new(
        row.Id,
        new DateTimeOffset(DateTime.SpecifyKind(row.OccurredDate, DateTimeKind.Utc)),
        row.ActorName,
        row.Source,
        row.Action,
        row.RecordType is { } type && row.RecordId is { } id ? new RecordRef(type, id) : null,
        row.RootType is { } rootType && row.RootId is { } rootId ? new RecordRef(rootType, rootId) : null,
        row.Summary,
        [.. AuditWriter.Deserialize(row.Changes)
            .Where(c => _fields.Shows(row.RecordType, c.Field, actor))
            .Select(c => new AuditChangeDto(c.Field, FieldLabel(row.RecordType, c.Field, actor.Language), c.Old, c.New))],
        row.CorrelationId);
}
