using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// <see cref="IDocuments"/>: drafts (this file), the computation of a document (<c>DocumentService.Compute.cs</c>), transitions and the issue
/// (<c>DocumentService.Issue.cs</c>), counter documents, successors and the chain (<c>DocumentService.Chain.cs</c>). The rules live in
/// <c>MatBiz.Domain.Documents</c>; this class stores and orders them.
/// </summary>
internal sealed partial class DocumentService(
    IBizHost host,
    KernelDbContext db,
    IDocumentTypes types,
    ITaxProfiles taxes,
    ICompanyReader companies,
    INumbers numbers,
    ILineExtensions extensions,
    IModules modules,
    IAuditLog audit,
    IServiceProvider services) : IDocuments
{
    /// <summary>The most lines a document has.</summary>
    public const int MaxLines = 1000;

    private CompanyDto? _company;

    /// <summary>The profile with the company's own notes (S-01), once a document was read or worked out that may name one; the standard notes hold without it.</summary>
    private TaxProfile? _profile;

    private BizActor Actor => host.Actor;

    private SupplyProposal Supply => new(taxes, services.GetRequiredService<Contracts.Items.IItemReader>(), services.GetRequiredService<Contracts.Contacts.IContactReader>());

    // ------------------------------------------------------------------------------------------------------------- reading

    public Task<IReadOnlyList<DocumentTypeDto>> TypesAsync(CancellationToken ct = default)
    {
        var company = RequireCompany();
        IReadOnlyList<DocumentTypeDto> list =
        [
            .. types.On(company)
                .Where(t => Actor.Has(t.Definition.ReadPermission))
                .Select(t => TypeDto(Settled(t.Definition))),
        ];
        return Task.FromResult(list);
    }

    public async Task<DocumentPage> ListAsync(DocumentQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var types = ReadAll(query);
        var unpriced = Unpriced(types);
        var page = (query.Page ?? new PageQuery()).Normalized();
        var all = db.Set<Document>().AsNoTracking().Where(d => types.Contains(d.TypeId));
        var matching = Matching(all, query);
        var total = await all.CountAsync(ct);
        var count = await matching.CountAsync(ct);
        var descending = query.Descending ?? true;
        var ordered = query.Sort switch
        {
            DocumentSorts.Number => descending
                ? matching.OrderBy(d => d.Number == null).ThenByDescending(d => d.Number).ThenByDescending(d => d.Id)
                : matching.OrderBy(d => d.Number == null).ThenBy(d => d.Number).ThenBy(d => d.Id),
            DocumentSorts.Gross when unpriced.Count == 0 => descending
                ? matching.OrderByDescending(d => d.GrossTotal).ThenByDescending(d => d.Id)
                : matching.OrderBy(d => d.GrossTotal).ThenBy(d => d.Id),
            DocumentSorts.Due => descending
                ? matching.OrderBy(d => d.DueDate == null).ThenByDescending(d => d.DueDate).ThenByDescending(d => d.Id)
                : matching.OrderBy(d => d.DueDate == null).ThenBy(d => d.DueDate).ThenBy(d => d.Id),
            _ => descending
                ? matching.OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.Id)
                : matching.OrderBy(d => d.DocumentDate).ThenBy(d => d.Id),
        };
        var rows = await ordered
            .Skip(page.Skip).Take(page.PageSize)
            .Select(d => new DocumentListItem
            {
                Id = d.AppId,
                TypeId = d.TypeId,
                Kind = d.Kind,
                Phase = d.Phase,
                State = d.State,
                Number = d.Number,
                DocumentDate = d.DocumentDate,
                DueDate = d.DueDate,
                ValidUntil = d.ValidUntil,
                ContactId = d.ContactAppId,
                ContactName = d.ContactName,
                Subject = d.Subject,
                PartnerNumber = d.PartnerNumber,
                NetTotal = unpriced.Contains(d.TypeId) ? 0m : d.NetTotal,
                GrossTotal = unpriced.Contains(d.TypeId) ? 0m : d.GrossTotal,
                Currency = d.Currency,
                LastSentDate = d.LastSentDate,
                Revision = d.Revision,
                Updated = d.UpdateDate,
            })
            .ToListAsync(ct);
        return new DocumentPage(rows, total, count, page.Page, page.PageSize);
    }

    public async Task<DocumentSummaryDto> SummaryAsync(DocumentQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var types = ReadAll(query);
        var unpriced = Unpriced(types);
        var sums = await Matching(db.Set<Document>().AsNoTracking().Where(d => types.Contains(d.TypeId)), query)
            .Select(d => new { d.Currency, Net = unpriced.Contains(d.TypeId) ? 0m : d.NetTotal, Gross = unpriced.Contains(d.TypeId) ? 0m : d.GrossTotal })
            .GroupBy(d => d.Currency)
            .Select(g => new { Currency = g.Key, Count = g.Count(), Net = g.Sum(d => d.Net), Gross = g.Sum(d => d.Gross) })
            .ToListAsync(ct);
        return new DocumentSummaryDto(
            sums.Sum(s => s.Count),
            [.. sums.OrderByDescending(s => s.Count).ThenBy(s => s.Currency, StringComparer.Ordinal).Select(s => new DocumentSumDto(s.Currency, s.Count, s.Net, s.Gross))]);
    }

    /// <summary>The documents of <paramref name="matching"/> that match <paramref name="query"/> (its page and order do not matter here).</summary>
    private IQueryable<Document> Matching(IQueryable<Document> matching, DocumentQuery query)
    {
        if (query.OpenFor is { } target)
        {
            matching = OpenFor(matching, target);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var bySource = types.All.Select(t => t.Definition).Where(t => t.OnlyFromSource && (t.Id == query.TypeId || query.AlsoTypes.Contains(t.Id))).Select(t => t.Id).ToList();
            var readable = types.On(Actor.CompanyId).Where(t => Actor.Has(t.Definition.ReadPermission)).Select(t => t.Definition.Id).ToList();
            foreach (var word in query.Search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var pattern = "%" + word.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
                matching = matching.Where(d => EF.Functions.ILike(d.Number ?? string.Empty, pattern)
                    || EF.Functions.ILike(d.Subject ?? string.Empty, pattern)
                    || EF.Functions.ILike(d.Reference ?? string.Empty, pattern)
                    || EF.Functions.ILike(d.ContactName ?? string.Empty, pattern)
                    || EF.Functions.ILike(d.PartnerNumber ?? string.Empty, pattern)

                    // a delivery note is looked for by the number of its order, by whoever may read orders
                    || (bySource.Contains(d.TypeId) && db.Set<DocumentLink>().Any(l => l.Kind == DocumentLinkKind.Successor && l.ToDocumentId == d.Id
                        && db.Set<Document>().Any(s => s.Id == l.FromDocumentId && readable.Contains(s.TypeId) && EF.Functions.ILike(s.Number ?? string.Empty, pattern)))));
            }
        }

        if (query.Reference is { Length: > 0 } reference)
        {
            matching = matching.Where(d => d.Reference == reference);
        }

        if (query.State is { Length: > 0 } state)
        {
            matching = matching.Where(d => d.State == state);
        }

        if (query.States is { Count: > 0 } states)
        {
            matching = matching.Where(d => states.Contains(d.State));
        }

        if (query.Kind is { } kind)
        {
            matching = matching.Where(d => d.Kind == kind);
        }

        if (query.DueBefore is { } dueBefore)
        {
            matching = matching.Where(d => d.DueDate != null && d.DueDate < dueBefore);
        }

        if (query.Phase is { } phase)
        {
            matching = matching.Where(d => d.Phase == phase);
        }

        if (query.ContactId is { } contact)
        {
            matching = matching.Where(d => d.ContactAppId == contact);
        }

        if (query.From is { } from)
        {
            matching = matching.Where(d => d.DocumentDate >= from);
        }

        if (query.To is { } to)
        {
            matching = matching.Where(d => d.DocumentDate <= to);
        }

        if (query.ValidUntilTo is { } validTo)
        {
            matching = matching.Where(d => d.ValidUntil != null && d.ValidUntil <= validTo);
        }

        return matching;
    }

    /// <summary>The types a query names, each of them on and open to the one who acts.</summary>
    private List<string> ReadAll(DocumentQuery query)
    {
        if (query.OpenFor is not null)
        {
            Read(query.OpenFor);
        }

        return [.. new[] { query.TypeId }.Concat(query.AlsoTypes ?? []).Distinct(StringComparer.Ordinal).Select(id => Read(id).Id)];
    }

    public async Task<IReadOnlyList<DocumentDto>> IssuedAsync(IssuedDocumentQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var readable = types.On(RequireCompany()).Select(t => t.Definition)
            .Where(t => query.TypeIds.Contains(t.Id, StringComparer.Ordinal) && Actor.Has(t.ReadPermission))
            .ToDictionary(t => t.Id, StringComparer.Ordinal);
        var documents = await IssuedOf(query, [.. readable.Keys])
            .OrderBy(d => d.IssuedAt).ThenBy(d => d.Id).Include(d => d.Lines.OrderBy(l => l.Position)).AsSplitQuery().ToListAsync(ct);
        await UseOwnNotesAsync(documents, ct);
        return [.. documents.Select(d => ToDto(d, readable[d.TypeId], []))];
    }

    public async Task<IReadOnlyList<IssuedTax>> IssuedTaxesAsync(IssuedDocumentQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var readable = types.On(RequireCompany()).Select(t => t.Definition)
            .Where(t => query.TypeIds.Contains(t.Id, StringComparer.Ordinal) && Actor.Has(t.ReadPermission)).Select(t => t.Id).ToList();
        var rows = await IssuedOf(query, readable).Select(d => new { d.Currency, d.TaxLines }).ToListAsync(ct);
        return
        [
            .. rows.SelectMany(r => (Read<List<TaxLine>>(r.TaxLines) ?? []).Select(t => (r.Currency, Line: t)))
                .GroupBy(t => (t.Currency, t.Line.CaseKey, t.Line.Percent))
                .Select(g => new IssuedTax(g.Key.Currency, g.Key.CaseKey, g.Key.Percent, g.Sum(t => t.Line.Net), g.Sum(t => t.Line.Tax))),
        ];
    }

    /// <summary>The issued documents of <paramref name="typeIds"/> that <paramref name="query"/> names, whatever its own types are.</summary>
    private IQueryable<Document> IssuedOf(IssuedDocumentQuery query, List<string> typeIds)
    {
        var matching = db.Set<Document>().AsNoTracking().Where(d => typeIds.Contains(d.TypeId) && d.IssuedAt != null);
        if (query.Ids is { } ids)
        {
            matching = matching.Where(d => ids.Contains(d.AppId));
        }

        if (query.ContactId is { } contact)
        {
            matching = matching.Where(d => d.ContactAppId == contact);
        }

        if (query.ByTaxDay)
        {
            // the rule of TaxDay.OfSale in SQL
            var originals = db.Set<Document>().AsNoTracking();
            var (first, last) = (query.From ?? DateOnly.MinValue, query.To ?? DateOnly.MaxValue);
            return matching
                .Select(d => new
                {
                    Document = d,
                    Day = d.Kind == DocumentKind.Correction
                        ? d.DocumentDate
                        : (d.Kind == DocumentKind.Cancellation
                            ? originals.Where(o => o.AppId == d.CounterOfAppId).Select(o => (DateOnly?)(o.SupplyDateTo ?? o.SupplyDate ?? o.DocumentDate)).FirstOrDefault()
                            : null) ?? d.SupplyDateTo ?? d.SupplyDate ?? d.DocumentDate,
                })
                .Where(d => d.Day >= first && d.Day <= last)
                .Select(d => d.Document);
        }

        if (query.From is { } from)
        {
            matching = query.BySupply
                ? matching.Where(d => (d.SupplyDateTo ?? d.SupplyDate ?? d.DocumentDate) >= from)
                : matching.Where(d => d.DocumentDate >= from);
        }

        if (query.To is { } to)
        {
            matching = query.BySupply
                ? matching.Where(d => (d.SupplyDateTo ?? d.SupplyDate ?? d.DocumentDate) <= to)
                : matching.Where(d => d.DocumentDate <= to);
        }

        return matching;
    }

    public async Task<IReadOnlyList<IssuedNumber>> IssuedNumbersAsync(IReadOnlyList<string> typeIds, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(typeIds);
        var readable = types.On(RequireCompany()).Select(t => t.Definition).Where(t => typeIds.Contains(t.Id, StringComparer.Ordinal) && Actor.Has(t.ReadPermission)).Select(t => t.Id).ToList();
        var rows = await db.Set<Document>().AsNoTracking()
            .Where(d => readable.Contains(d.TypeId) && d.IssuedAt != null && d.Number != null && d.DocumentDate >= from && d.DocumentDate <= to)
            .OrderBy(d => d.Id)
            .Select(d => new { d.TypeId, Number = d.Number!, d.DocumentDate, d.NumberRange, d.NumberCounter, d.NumberPeriod })
            .ToListAsync(ct);
        var own = await db.Set<NumberRange>().AsNoTracking().ToDictionaryAsync(r => r.RangeKey, r => r.Pattern, StringComparer.Ordinal, ct);
        var patterns = modules.Contributions<NumberRangeDefinition>(RequireCompany()).ToDictionary(r => r.Key, r => own.GetValueOrDefault(r.Key) ?? r.DefaultPattern, StringComparer.Ordinal);
        return [.. rows.Select(r => new IssuedNumber(r.TypeId, r.Number, r.DocumentDate, r.NumberRange, r.NumberRange is null ? null : patterns.GetValueOrDefault(r.NumberRange))
        {
            Counter = r.NumberCounter,
            Period = r.NumberPeriod,
        })];
    }

    public async Task<DocumentDto?> GetAsync(Guid appId, CancellationToken ct = default)
    {
        var document = await LoadAsync(appId, tracking: false, ct);
        if (document is null)
        {
            return null;
        }

        var type = Read(document.TypeId);
        if (document.IsFixed)
        {
            return ToDto(document, type, []);
        }

        // a draft is alive: its problems are those of now
        var problems = await ComputeAsync(document, type, LineStage.Draft, [], ct);
        return ToDto(document, type, problems);
    }

    // ------------------------------------------------------------------------------------------------------------- drafts

    public async Task<DocumentDto> CreateAsync(string typeId, DocumentInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var type = Write(typeId);
        if (type.OnlyFromSource)
        {
            throw new BizException("source_required", "doc.Error.SourceRequired") { Field = nameof(SuccessorInput.Sources) };
        }

        await RequireFreeIdAsync(input.Id, ct);
        var document = await NewAsync(type, input.Id, ct);
        input = await WithOwnLineIdsAsync(document, input, ct);
        var inputProblems = await ApplyAsync(document, input, type, ct);
        return await SaveNewAsync(document, type, inputProblems, ct);
    }

    public async Task<DocumentDto> UpdateAsync(Guid appId, DocumentInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        try
        {
            return await ReplaceAsync(appId, input, revision, ct);
        }
        catch
        {
            // a refused change leaves nothing behind: the caller may read and save again in this scope
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<DocumentDto> ReplaceAsync(Guid appId, DocumentInput input, long? revision, CancellationToken ct)
    {
        await using var transaction = await BeginAsync(ct);
        await LockAsync([appId], ct);
        var document = await LoadAsync(appId, tracking: true, ct) ?? throw NotFound();
        var type = Write(document.TypeId);
        db.ExpectRevision(document, revision);
        RequireDraft(document);
        input = await WithOwnLineIdsAsync(document, input, ct);
        var inputProblems = await ApplyAsync(document, input, type, ct);
        var problems = await ComputeAsync(document, type, LineStage.Draft, inputProblems, ct);

        // a change of a line alone is a change of the document: its revision follows on purpose (an old revision of a page of a line is a conflict),
        // not by chance through the formatting of jsonb (V-05)
        if (db.ChangeTracker.Entries<DocumentLine>().Any(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            db.Entry(document).Property(nameof(BizEntity.UpdateDate)).IsModified = true;
        }

        await db.SaveChangesAsync(ct);
        await SavedAsync(document, type, isNew: false, transaction.GetDbTransaction(), ct);
        await transaction.CommitAsync(ct);
        return ToDto(document, type, problems);
    }

    public async Task DeleteDraftAsync(Guid appId, long? revision, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync([appId], ct);
        var document = await LoadAsync(appId, tracking: true, ct) ?? throw NotFound();
        var type = Read(document.TypeId);
        Actor.Demand(type.DeletePermission);
        db.ExpectRevision(document, revision);
        RequireDraft(document);

        foreach (var line in document.Lines)
        {
            db.Remove(line);
        }

        db.Remove(document);
        var links = await db.Set<DocumentLink>().Where(l => l.FromDocumentId == document.Id || l.ToDocumentId == document.Id).ToListAsync(ct);
        db.RemoveRange(links);

        // modules let go of what they reserved for the draft (time entries, sections of a site …)
        db.Publish(DocumentEvents.Deleted, DocumentEvents.Version, new DocumentDeletedEvent(document.AppId, document.TypeId, document.Number));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<DocumentDto> CalculateAsync(string typeId, DocumentInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var type = Write(typeId);

        // a stored draft is worked out as what it is (V-09): a counter document with the prices of its original, a bill with what is open of its order
        var stored = input.Id is { } id && id != Guid.Empty ? await LoadAsync(id, tracking: false, ct) : null;
        var document = stored is { IsFixed: false } && stored.TypeId == type.Id ? stored : await NewAsync(type, input.Id, ct);
        var inputProblems = await ApplyAsync(document, input, type, ct);
        var problems = await ComputeAsync(document, type, LineStage.Draft, inputProblems, ct);
        if (type.NumberAt == NumberAt.Created && document.Number is null)
        {
            document.Number = await numbers.PeekAsync(type.NumberRange, document.DocumentDate, ct);
        }

        var dto = ToDto(document, type, problems);

        return dto;
    }

    public async Task<DocumentDto> SetSentDatesAsync(Guid appId, DateOnly sentAt, CancellationToken ct = default)
    {
        var document = await LoadAsync(appId, tracking: true, ct) ?? throw NotFound();
        var type = Read(document.TypeId);
        Actor.Demand(type.WritePermission);
        document.SetSent(sentAt);
        await db.SaveChangesAsync(ct);
        return ToDto(document, type, document.IsFixed ? [] : await ComputeAsync(document, type, LineStage.Draft, [], ct));
    }

    public async Task<DocumentVerificationDto> VerifyAsync(Guid appId, CancellationToken ct = default)
    {
        var document = await LoadAsync(appId, tracking: false, ct) ?? throw NotFound();
        Read(document.TypeId);
        if (!document.IsFixed || (document.Phase == DocumentPhase.Cancelled && document.IssuedAt is null && document.ContentHash is null))
        {
            // a draft, or one given up before its issue (V-06): there is no hash to hold the content against
            return new DocumentVerificationDto(document.AppId, false, true, null, null);
        }

        var computed = DocumentHash.ComputeLike(await HashContentAsync(document, ct), document.ContentHash);
        return new DocumentVerificationDto(document.AppId, true, string.Equals(computed, document.ContentHash, StringComparison.Ordinal), document.ContentHash, computed);
    }

    /// <summary>Saves a new document (with its number when the type numbers at creation) in one transaction.</summary>
    private async Task<DocumentDto> SaveNewAsync(Document document, DocumentTypeDefinition type, IReadOnlyList<DocumentProblemDto> inputProblems, CancellationToken ct)
    {
        var problems = await ComputeAsync(document, type, LineStage.Draft, inputProblems, ct);
        db.Add(document);
        await using var transaction = await BeginAsync(ct);
        if (type.NumberAt == NumberAt.Created)
        {
            await TakeNumberAsync(document, type.NumberRange, ct);
        }

        try
        {
            await db.SaveChangesAsync(ct);
            await SavedAsync(document, type, isNew: true, transaction.GetDbTransaction(), ct);
            await transaction.CommitAsync(ct);
        }
        catch
        {
            // a refused save (the id of another post of the same moment) leaves nothing behind: the caller may read and save again in this scope
            db.ChangeTracker.Clear();
            throw;
        }

        return ToDto(document, type, problems);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>Takes the next number of <paramref name="range"/> for <paramref name="document"/> and keeps with it how it was counted, whatever becomes of the pattern of the range (R-07).</summary>
    private async Task TakeNumberAsync(Document document, string range, CancellationToken ct)
    {
        var taken = await numbers.TakeAsync(db, range, document.DocumentDate, ct);
        (document.NumberRange, document.Number, document.NumberCounter, document.NumberPeriod) = (range, taken.Number, taken.Counter, taken.Period);
    }

    private async Task<Document> NewAsync(DocumentTypeDefinition type, Guid? id, CancellationToken ct) => new()
    {
        AppId = id is { } given && given != Guid.Empty ? given : Guid.CreateVersion7(),
        TypeId = type.Id,
        WithoutPrices = !type.PricesAudited,
        Kind = DocumentKind.Regular,
        Phase = DocumentPhase.Draft,
        State = type.Flow.Initial.Key,
        NumberRange = type.NumberRange,
        DocumentDate = CompanyClock.DayOf(host.Clock.GetUtcNow(), (await CompanyAsync(ct)).TimeZone),
    };

    public async Task RequireFreeIdAsync(Guid? id, CancellationToken ct = default)
    {
        if (id is { } wanted && wanted != Guid.Empty && await db.Set<Document>().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(d => d.AppId == wanted, ct))
        {
            throw new BizException("invalid", "doc.Error.IdTaken") { Field = nameof(DocumentInput.Id) };
        }
    }

    /// <summary>
    /// The ids of the lines a client sends, before the input goes onto the document: a line that was removed from this document comes back as
    /// the line it was (with the line it was made from), and an id another document's line has makes a new line with an id of its own.
    /// </summary>
    private async Task<DocumentInput> WithOwnLineIdsAsync(Document document, DocumentInput input, CancellationToken ct)
    {
        var here = document.Lines.Select(l => l.AppId).ToHashSet();
        var unknown = (input.Lines ?? []).Select(l => l.Id).OfType<Guid>().Where(id => id != Guid.Empty && !here.Contains(id)).Distinct().ToList();
        if (unknown.Count == 0)
        {
            return input;
        }

        var taken = await db.Set<DocumentLine>().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AsNoTracking()
            .Where(l => unknown.Contains(l.AppId))
            .Select(l => new { l.AppId, l.DocumentId })
            .ToDictionaryAsync(l => l.AppId, l => l.DocumentId, ct);
        var back = taken.Where(l => document.Id != 0 && l.Value == document.Id).Select(l => l.Key).ToList();
        if (back.Count > 0)
        {
            foreach (var line in await db.Set<DocumentLine>().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).Where(l => back.Contains(l.AppId)).ToListAsync(ct))
            {
                line.UpdateState = UpdateState.Updated;
                line.Document = document;
                if (!document.Lines.Contains(line))
                {
                    document.Lines.Add(line);
                }
            }
        }

        return input with { Lines = [.. input.Lines!.Select(l => l.Id is { } id && taken.ContainsKey(id) && !back.Contains(id) ? l with { Id = null } : l)] };
    }

    /// <summary>A document of the company with its lines in their order.</summary>
    private async Task<Document?> LoadAsync(Guid appId, bool tracking, CancellationToken ct)
    {
        RequireCompany();
        var query = db.Set<Document>().Include(d => d.Lines.OrderBy(l => l.Position)).AsSplitQuery();
        var document = await (tracking ? query : query.AsNoTracking()).FirstOrDefaultAsync(d => d.AppId == appId, ct);
        if (document is not null)
        {
            // the audit log of a type without prices names none
            document.WithoutPrices = types.Find(document.TypeId)?.Definition.PricesAudited == false;

            // the history of a line names its document (also for lines loaded without tracking)
            foreach (var line in document.Lines)
            {
                line.Document = document;
            }

            await UseOwnNotesAsync([document], ct);
        }

        return document;
    }

    /// <summary>
    /// Loads the profile when one of <paramref name="documents"/> has a note in the words of the company and not its wording (a draft, or issued before that was stored): its key names a wording
    /// that never changes.
    /// </summary>
    private async Task UseOwnNotesAsync(IEnumerable<Document> documents, CancellationToken ct)
    {
        if (documents.Any(d => (d.TaxNotes is null || !d.IsFixed) && d.Lines.Any(l => l.TaxNoteKey is { } key && TaxProfile.StandardNoteKey(key) != key)))
        {
            _profile = await taxes.ForCompanyAsync(ct);
        }
    }

    /// <summary>The text of a note in the words of the company, or the standard one.</summary>
    private string NoteText(string key, string? language) => (_profile ?? TaxProfiles.Germany).NoteText(key, language);

    /// <summary>The type, when its module is on and the one who acts may read it.</summary>
    private DocumentTypeDefinition Read(string? typeId)
    {
        var type = Settled(types.Require(typeId, RequireCompany()).Definition);
        Actor.Demand(type.ReadPermission);
        return type;
    }

    /// <summary>The type, when its module is on and the one who acts may write it.</summary>
    private DocumentTypeDefinition Write(string? typeId)
    {
        var type = Read(typeId);
        Actor.Demand(type.WritePermission);
        return type;
    }

    private static void RequireDraft(Document document)
    {
        if (document.IsFixed)
        {
            throw Issued();
        }
    }

    private long RequireCompany() => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    private async Task<CompanyDto> CompanyAsync(CancellationToken ct) => _company ??= await companies.CurrentAsync(ct);

    private string T(string key, params object[] args) => Text.In(Actor.Language, key, args);

    internal static BizException NotFound() => new("not_found", "doc.Error.NotFound");

    internal static BizException Issued() => new(DocumentGuard.IssuedCode, "doc.Error.Issued");
}
