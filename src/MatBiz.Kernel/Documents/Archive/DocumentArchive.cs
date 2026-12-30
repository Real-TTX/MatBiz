using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.People;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Rights;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents.Archive;

/// <summary><see cref="IDocumentArchive"/> over the tables of the document core.</summary>
internal sealed class DocumentArchive(
    IBizHost host, KernelDbContext db, DocumentService documents, IDocumentTypes types, IModules modules, IPeopleReader people, AuditFields fields) : IDocumentArchive
{
    /// <summary>How many documents are in memory together.</summary>
    internal const int Batch = 100;

    /// <summary>How far the clock of the server may have been put back between two issues before their order is a finding.</summary>
    private const string ClockSlack = "5 minutes";

    public async IAsyncEnumerable<ArchivedDocument> IssuedAsync(DateOnly from, DateOnly to, ArchiveParts parts = ArchiveParts.None, [EnumeratorCancellation] CancellationToken ct = default)
    {
        Demand();
        var (at, id) = (DateTime.MinValue, 0L);
        while (true)
        {
            var found = InPeriod(from, to).Where(d => d.IssuedAt != null);
            if (id > 0)
            {
                // the place after the last one read: what is issued meanwhile comes later, nothing is read twice
                found = found.Where(d => d.IssuedAt > at || (d.IssuedAt == at && d.Id > id));
            }

            var rows = await found.OrderBy(d => d.IssuedAt).ThenBy(d => d.Id).Take(Batch).Include(d => d.Lines.OrderBy(l => l.Position)).AsSplitQuery().ToListAsync(ct);
            if (rows.Count == 0)
            {
                yield break;
            }

            var beside = await BesideAsync(rows, parts, ct);
            foreach (var row in rows)
            {
                yield return await MakeAsync(row, beside, ct);
            }

            if (rows.Count < Batch)
            {
                yield break;
            }

            (at, id) = (rows[^1].IssuedAt!.Value, rows[^1].Id);
        }
    }

    public async Task<int> CountAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Demand();
        return await InPeriod(from, to).CountAsync(d => d.IssuedAt != null, ct);
    }

    public async Task<IReadOnlyList<NumberFinding>> NumbersAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Demand();

        // a range whose numbers may be given to drafts has gaps by right; the numbers of the others are given at the issue alone
        var counted = types.All.Select(t => t.Definition).Where(t => t is { NumberAt: NumberAt.Issued, NumberAtSetting: null }).Select(t => t.Id).ToArray();
        var company = host.Actor.CompanyId!.Value;
        var table = Table("Document");
        var (day, args) = DaySql("d", [company, counted, Iso(from), Iso(to)]);
        var sql =
            "SELECT * FROM (SELECT d.\"AppId\" AS \"Id\", d.\"TypeId\", d.\"Number\", d.\"DocumentDate\" AS \"Date\", d.\"NumberRange\" AS \"Range\", d.\"NumberCounter\" AS \"Counter\", d.\"NumberPeriod\" AS \"Period\","
            + " lag(d.\"Number\") OVER w AS \"PreviousNumber\", lag(d.\"NumberCounter\") OVER w AS \"PreviousCounter\", lag(d.\"DocumentDate\") OVER w AS \"PreviousDate\","
            + " COALESCE(d.\"IssuedAt\" < lag(d.\"IssuedAt\") OVER w - interval '" + ClockSlack + "', false) AS \"IsLate\", " + day + " AS \"Day\""
            + " FROM " + table + " d WHERE d.\"CompanyId\" = {0} AND d.\"TypeId\" = ANY ({1}) AND d.\"IssuedAt\" IS NOT NULL AND d.\"NumberCounter\" IS NOT NULL"
            + " WINDOW w AS (PARTITION BY d.\"NumberRange\", d.\"NumberPeriod\" ORDER BY d.\"NumberCounter\", d.\"Id\")) n"
            + " WHERE n.\"Day\" BETWEEN {2} AND {3} AND (n.\"Counter\" - n.\"PreviousCounter\" > 1 OR n.\"IsLate\") ORDER BY n.\"Range\", n.\"Period\", n.\"Counter\"";
#pragma warning disable EF1003 // the parts put together are names of tables and fields, no input
        var steps = await db.Database.SqlQueryRaw<NumberStep>(sql, args).ToListAsync(ct);
#pragma warning restore EF1003
        var patterns = await PatternsAsync(ct);
        var older = await OlderAsync(counted, ct);
        var findings = new List<NumberFinding>();
        foreach (var step in steps)
        {
            if (step.IsLate)
            {
                findings.Add(new NumberFinding(NumberFlaw.Order, step.Number, step.Number, 1, step.Number, step.TypeId, step.Id)
                {
                    Range = step.Range, Period = step.Period, FirstCounter = step.Counter, LastCounter = step.Counter, Day = DateOnly.ParseExact(step.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                });
            }

            // a range with numbers from before the counter was stored is judged below, all of it together
            if (step.PreviousCounter is null || step.Counter - step.PreviousCounter <= 1 || older.ContainsKey(step.Range ?? string.Empty))
            {
                continue;
            }

            var pattern = patterns.GetValueOrDefault(step.Range ?? string.Empty);
            findings.AddRange(NumberGaps.Find(
                [
                    new RangeNumber(step.PreviousNumber!, step.PreviousDate!.Value, step.Range, pattern) { Counter = step.PreviousCounter, Period = step.Period },
                    new RangeNumber(step.Number, step.Date, step.Range, pattern) { Counter = step.Counter, Period = step.Period },
                ]).Select(g => new NumberFinding(NumberFlaw.Gap, g.First, g.Last, g.Count, g.Before, step.TypeId, step.Id)
                {
                    Range = step.Range, Period = step.Period, FirstCounter = step.PreviousCounter + 1, LastCounter = step.Counter - 1, Day = DateOnly.ParseExact(step.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                }));
        }

        foreach (var (range, numbers) in older)
        {
            var byNumber = numbers.DistinctBy(n => n.Number, StringComparer.Ordinal).ToDictionary(n => n.Number, StringComparer.Ordinal);
            var pattern = patterns.GetValueOrDefault(range);
            findings.AddRange(NumberGaps.Find(numbers.Select(n => new RangeNumber(n.Number, n.Date, range, pattern) { Counter = n.Counter, Period = n.Period }))
                .Select(g => (Gap: g, At: byNumber[g.Before])).Where(g => g.At.Date >= from && g.At.Date <= to)
                .Select(g => new NumberFinding(NumberFlaw.Gap, g.Gap.First, g.Gap.Last, g.Gap.Count, g.Gap.Before, g.At.TypeId, g.At.Id) { Range = range, Period = g.At.Period, Day = g.At.Date }));
        }

        return findings;
    }

    public async Task<(int Count, IReadOnlyList<ArchivedDraft> Drafts)> DraftsAsync(DateOnly from, DateOnly to, int most, CancellationToken ct = default)
    {
        Demand();
        var booking = types.All.Select(t => t.Definition).Where(Books).Select(t => t.Id).ToList();
        var drafts = InPeriod(from, to).Where(d => d.Phase == DocumentPhase.Draft && booking.Contains(d.TypeId));
        var count = await drafts.CountAsync(ct);
        var rows = await drafts.OrderBy(d => d.DocumentDate).ThenBy(d => d.Id).Take(most).ToListAsync(ct);
        return (count, [.. rows.Select(d => new ArchivedDraft(d.AppId, d.TypeId, DocumentService.BookingDay(d, types.Find(d.TypeId)?.Definition), d.ContactName))]);
    }

    public async Task<byte[]?> PaperAsync(long paperId, CancellationToken ct = default)
    {
        Demand();
        return await db.Set<DocumentArtifact>().AsNoTracking().Where(a => a.Id == paperId).Select(a => a.Content).FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<ArchivedYear>> YearsAsync(CancellationToken ct = default)
    {
        Demand();
        var billing = types.All.Select(t => t.Definition).Where(Books).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var (day, args) = DaySql("d", [host.Actor.CompanyId!.Value]);
        var sql = "SELECT n.\"TypeId\", n.\"Year\", count(*)::int AS \"Count\" FROM (SELECT d.\"TypeId\", left(" + day + ", 4) AS \"Year\" FROM " + Table("Document")
            + " d WHERE d.\"CompanyId\" = {0} AND d.\"IssuedAt\" IS NOT NULL) n GROUP BY n.\"TypeId\", n.\"Year\"";
#pragma warning disable EF1003 // the parts put together are names of tables and fields, no input
        var rows = await db.Database.SqlQueryRaw<YearRow>(sql, args).ToListAsync(ct);
#pragma warning restore EF1003
        return
        [
            .. rows.GroupBy(r => (Year: int.Parse(r.Year, CultureInfo.InvariantCulture), IsBilling: billing.Contains(r.TypeId)))
                .OrderByDescending(g => g.Key.Year).ThenByDescending(g => g.Key.IsBilling).Select(g => new ArchivedYear(g.Key.Year, g.Key.IsBilling, g.Sum(r => r.Count))),
        ];
    }

    public async Task<IReadOnlyList<ArchivedCase>> CasesAsync(CancellationToken ct = default)
    {
        Demand();
        var cases = await db.Set<Document>().AsNoTracking().Where(d => d.IssuedAt != null).SelectMany(d => d.Lines).Where(l => l.Kind == DocumentLineKind.Item && l.TaxCase != null)
            .GroupBy(l => new { l.TaxCase, l.TaxPercent }).Select(g => new { g.Key.TaxCase, g.Key.TaxPercent, Lines = g.Count() }).ToListAsync(ct);
        return [.. cases.OrderBy(c => c.TaxCase, StringComparer.Ordinal).ThenByDescending(c => c.TaxPercent).Select(c => new ArchivedCase(c.TaxCase!, c.TaxPercent, c.Lines))];
    }

    public async Task<ArchivedFirst?> FirstAsync(CancellationToken ct = default)
    {
        Demand();
        var (day, args) = DaySql("d", [host.Actor.CompanyId!.Value, Iso(DocumentService.FirstBookingDay)]);
        var sql = "SELECT * FROM (SELECT d.\"AppId\" AS \"Id\", d.\"TypeId\", d.\"Number\", " + day + " AS \"Day\" FROM " + Table("Document")
            + " d WHERE d.\"CompanyId\" = {0} AND d.\"IssuedAt\" IS NOT NULL) n WHERE n.\"Day\" >= {1} AND n.\"Day\" < '3000' ORDER BY n.\"Day\", n.\"Id\" LIMIT 1";
#pragma warning disable EF1003 // the parts put together are names of tables and fields, no input
        var first = (await db.Database.SqlQueryRaw<FirstRow>(sql, args).ToListAsync(ct)).SingleOrDefault();
#pragma warning restore EF1003
        return first is null ? null : new ArchivedFirst(DateOnly.ParseExact(first.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture), first.Id, first.TypeId, first.Number);
    }

    public async Task<ArchivedDocument?> FindAsync(Guid documentId, ArchiveParts parts = ArchiveParts.None, CancellationToken ct = default)
    {
        Demand();
        var row = await db.Set<Document>().AsNoTracking().Include(d => d.Lines.OrderBy(l => l.Position)).FirstOrDefaultAsync(d => d.AppId == documentId && d.IssuedAt != null, ct);
        return row is null ? null : await MakeAsync(row, await BesideAsync([row], parts, ct), ct);
    }

    public async Task<ArchivedMoment?> MomentAsync(Guid documentId, CancellationToken ct = default)
    {
        Demand();
        var row = await db.Set<Document>().AsNoTracking().FirstOrDefaultAsync(d => d.AppId == documentId && d.IssuedAt != null, ct);
        var type = types.Find(row?.TypeId)?.Definition;

        // a type nobody knows any more: the longer period is the safe one
        return row is null ? null : new ArchivedMoment(DocumentService.BookingDay(row, type), type is null || Books(type));
    }

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What belongs to a portion of documents, read in one go.</summary>
    private sealed record Beside(ILookup<Guid, ArchivedPaper> Papers, ILookup<long, Guid> Sources, ILookup<Guid, ArchivedEntry> History, IReadOnlyDictionary<long, string> People,
        ILookup<Guid, ArchivedAttachment> Attachments);

    private async Task<Beside> BesideAsync(List<Document> rows, ArchiveParts parts, CancellationToken ct)
    {
        var (ids, keys) = (rows.Select(r => r.AppId).ToArray(), rows.Select(r => r.Id).ToList());
        var papers = Array.Empty<(Guid Document, ArchivedPaper Paper)>().ToLookup(p => p.Document, p => p.Paper);
        if (parts.HasFlag(ArchiveParts.Papers))
        {
            // the database hashes the bytes itself: no paper is fetched to be checked
#pragma warning disable EF1003 // the name of the table is no input
            var broken = (await db.Database.SqlQueryRaw<long>(
                "SELECT a.\"Id\" AS \"Value\" FROM " + Table("DocumentArtifact") + " a WHERE a.\"CompanyId\" = {0} AND a.\"DocumentAppId\" = ANY ({1}) AND encode(sha256(a.\"Content\"), 'hex') <> a.\"Sha256\"",
                host.Actor.CompanyId!.Value, ids).ToListAsync(ct)).ToHashSet();
#pragma warning restore EF1003
            papers = (await db.Set<DocumentArtifact>().AsNoTracking().Where(a => ids.Contains(a.DocumentAppId)).OrderBy(a => a.Id)
                    .Select(a => new { a.Id, a.DocumentAppId, a.Kind, a.FileName, a.Length, a.Sha256 }).ToListAsync(ct))
                .ToLookup(a => a.DocumentAppId, a => new ArchivedPaper(a.Id, a.Kind, a.FileName, a.Length, a.Sha256, !broken.Contains(a.Id)));
        }

        var sources = Array.Empty<(long Document, Guid Source)>().ToLookup(p => p.Document, p => p.Source);
        if (parts.HasFlag(ArchiveParts.Sources))
        {
            sources = (await db.Set<DocumentLink>().AsNoTracking().Where(l => keys.Contains(l.ToDocumentId)).OrderBy(l => l.Id)
                    .Join(db.Set<Document>(), l => l.FromDocumentId, d => d.Id, (l, d) => new { l.ToDocumentId, d.AppId }).ToListAsync(ct))
                .ToLookup(l => l.ToDocumentId, l => l.AppId);
        }

        var history = Array.Empty<(Guid Document, ArchivedEntry Entry)>().ToLookup(p => p.Document, p => p.Entry);
        if (parts.HasFlag(ArchiveParts.History))
        {
            var company = host.Actor.CompanyId!.Value;
            history = (await db.Set<AuditLog>().AsNoTracking().Where(a => a.CompanyId == company && a.RootType == DocumentRecord.Type && a.RootId != null && ids.Contains(a.RootId.Value)).OrderBy(a => a.Id)
                    .Select(a => new { a.RootId, a.RecordType, a.OccurredDate, a.ActorName, a.Action, a.Summary, a.Changes }).ToListAsync(ct))
                .ToLookup(a => a.RootId!.Value, a => new ArchivedEntry(a.OccurredDate, a.ActorName, a.Action, a.Summary, Open(a.RecordType, a.Changes)));
        }

        var attachments = Array.Empty<(Guid Document, ArchivedAttachment File)>().ToLookup(p => p.Document, p => p.File);
        if (parts.HasFlag(ArchiveParts.Attachments))
        {
            // what hangs on a paper of a partner is the paper itself when somebody typed it in
            var kinds = types.All.Select(t => t.Definition).Where(t => t.IsReceived).ToDictionary(t => t.Id, t => t.RecordType ?? DocumentRecord.Type, StringComparer.Ordinal);
            var received = rows.Where(r => kinds.ContainsKey(r.TypeId)).Select(r => r.AppId).ToArray();
            var records = kinds.Values.Distinct(StringComparer.Ordinal).ToArray();
            attachments = (await db.Set<Attachment>().AsNoTracking().Where(a => received.Contains(a.RecordId) && records.Contains(a.RecordType)).OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
                    .Select(a => new { a.RecordId, a.StoredFile.AppId, a.StoredFile.Sha256 }).ToListAsync(ct))
                .ToLookup(a => a.RecordId, a => new ArchivedAttachment(a.AppId, a.Sha256));
        }

        var issuers = rows.Select(r => r.IssuedBy).OfType<long>().Distinct().ToList();
        var names = issuers.Count == 0 ? [] : (await people.FindAsync(issuers, ct)).ToDictionary(p => p.PersonId, p => p.Name);
        return new Beside(papers, sources, history, names, attachments);
    }

    /// <summary>
    /// The changes of an entry without the fields only some may read (<see cref="AuditRightAttribute"/>): the archive leaves the house, whoever asks for it, so a field stays
    /// only when its right is one every reader has. The entry itself always stays.
    /// </summary>
    private string? Open(string? recordType, string? changes)
    {
        var all = AuditWriter.Deserialize(changes);
        var open = all.Where(c => !fields.IsGuarded(recordType, c.Field, out var right) || (right is not null && ReaderRights.Contains(right))).ToList();
        return open.Count == all.Count ? changes : AuditWriter.Serialize(open);
    }

    private HashSet<string> ReaderRights => field ??= modules.AllContributions<RightDefinition>().Where(r => r.Level == RightLevel.Viewer).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);

    private async Task<ArchivedDocument> MakeAsync(Document d, Beside beside, CancellationToken ct)
    {
        var type = types.Find(d.TypeId)?.Definition;
        var party = Read<DocumentPartyDto>(d.Contact);
        return new ArchivedDocument
        {
            Id = d.AppId,
            TypeId = d.TypeId,
            TypeKey = type?.NameKey ?? d.TypeId,
            Direction = type?.Direction,
            ShowPrices = type?.ShowPrices ?? true,
            Bills = type is { ShowPrices: true, NumberAt: NumberAt.Issued, Direction: TaxDirection.Output },
            IsReceived = type?.IsReceived ?? false,
            Kind = d.Kind,
            Number = d.Number,
            NumberRange = d.NumberRange,
            NumberCounter = d.NumberCounter,
            PartnerNumber = d.PartnerNumber,
            Phase = d.Phase,
            State = d.State,
            StateChangedAt = d.StateChangedAt,
            StateReason = d.StateReason,
            DocumentDate = d.DocumentDate,
            BookingDay = DocumentService.BookingDay(d, type),
            SupplyDate = d.SupplyDate,
            SupplyDateTo = d.SupplyDateTo,
            DueDate = d.DueDate,
            ContactId = d.ContactAppId,
            ContactNumber = party?.Number,

            // the one the hash covers, not the column the lists search in
            ContactName = party?.Name ?? d.ContactName,
            ContactCountry = party?.Country,
            ContactVatId = party?.VatId,
            Currency = d.Currency,
            Net = d.NetTotal,
            Tax = d.TaxTotal,
            Gross = d.GrossTotal,
            TaxLines = Read<List<TaxLine>>(d.TaxLines) ?? [],
            Lines =
            [
                .. d.Lines.Select(l => new ArchivedLine
                {
                    Position = l.Position, Kind = l.Kind, ItemNumber = l.ItemNumber, Name = l.Name, Description = l.Description, Quantity = l.Quantity, Unit = l.Unit, UnitPrice = l.UnitPrice,
                    DiscountPercent = l.DiscountPercent, Amount = l.Amount, TaxCase = l.Decision?.CaseKey, TaxPercent = l.TaxPercent,
                }),
            ],
            CounterOf = d.CounterOfAppId,
            Reference = d.Reference,
            IssuedAt = d.IssuedAt!.Value,
            IssuedBy = d.IssuedBy is { } person ? beside.People.GetValueOrDefault(person) : null,
            Hash = d.ContentHash,
            ComputedHash = DocumentHash.ComputeLike(await documents.HashContentAsync(d, ct), d.ContentHash),
            EInvoice = d.EInvoiceFormat,
            Papers = [.. beside.Papers[d.AppId]],
            Attachments = [.. beside.Attachments[d.AppId]],
            Sources = [.. beside.Sources[d.Id]],
            History = [.. beside.History[d.AppId]],
            Fields = d.Fields,
        };
    }

    /// <summary>The documents with a booking day in the period, drafts among them.</summary>
    private IQueryable<Document> InPeriod(DateOnly from, DateOnly to)
    {
        var (day, args) = DaySql("d", [Iso(from), Iso(to)]);
#pragma warning disable EF1003 // the parts put together are names of tables and fields, no input
        return db.Set<Document>().FromSqlRaw("SELECT d.* FROM " + Table("Document") + " d WHERE " + day + " BETWEEN {0} AND {1}", args).AsNoTracking();
#pragma warning restore EF1003
    }

    /// <summary>
    /// <see cref="DocumentService.BookingDay(Document, DocumentTypeDefinition)"/> in SQL, as a text <c>yyyy-MM-dd</c>, which sorts like the day; what it needs is put behind <paramref name="args"/>.
    /// </summary>
    private (string Sql, object[] Args) DaySql(string alias, object[] args)
    {
        var all = args.ToList();
        var cases = string.Empty;

        // the later field first, as there
        foreach (var field in types.All.Select(t => t.Definition).SelectMany(t => new[] { (Rank: 0, Key: t.LateBookingField, t.Id), (Rank: 1, Key: t.BookingDateField, t.Id) })
            .Where(f => f.Key is not null).GroupBy(f => (f.Rank, f.Key)).OrderBy(g => g.Key.Rank).ThenBy(g => g.Key.Key, StringComparer.Ordinal))
        {
            var (ids, key) = ("{" + all.Count + "}", "{" + (all.Count + 1) + "}");
            all.Add(field.Select(t => t.Id).ToArray());
            all.Add(field.Key.Key!);
            cases += $" WHEN {alias}.\"TypeId\" = ANY ({ids}) AND {alias}.\"Fields\"->>{key} LIKE '____-__-__' THEN {alias}.\"Fields\"->>{key}";
        }

        var date = $"to_char({alias}.\"DocumentDate\", 'YYYY-MM-DD')";
        return (cases.Length == 0 ? date : "(CASE" + cases + " ELSE " + date + " END) COLLATE \"C\"", [.. all]);
    }

    // ------------------------------------------------------------------------------------------------------------- numbers

    private sealed record NumberStep(
        Guid Id, string TypeId, string Number, DateOnly Date, string? Range, long Counter, string? Period, string? PreviousNumber, long? PreviousCounter, DateOnly? PreviousDate, bool IsLate, string Day);

    private sealed record YearRow(string TypeId, string Year, int Count);

    private sealed record FirstRow(Guid Id, string TypeId, string? Number, string Day);

    private sealed record OldNumber(Guid Id, string TypeId, string Number, DateOnly Date, long? Counter, string? Period);

    /// <summary>The numbers of the ranges that have some from before the counter was stored with them (R-07): only their pattern tells what is missing, so all of them are needed.</summary>
    private async Task<Dictionary<string, List<OldNumber>>> OlderAsync(string[] counted, CancellationToken ct)
    {
        var issued = db.Set<Document>().AsNoTracking().Where(d => counted.Contains(d.TypeId) && d.IssuedAt != null && d.Number != null);
        var ranges = await issued.Where(d => d.NumberCounter == null).Select(d => d.NumberRange).Distinct().ToListAsync(ct);
        var found = new Dictionary<string, List<OldNumber>>(StringComparer.Ordinal);
        foreach (var range in ranges)
        {
            found[range ?? string.Empty] = await issued.Where(d => d.NumberRange == range).OrderBy(d => d.Id)
                .Select(d => new OldNumber(d.AppId, d.TypeId, d.Number!, d.DocumentDate, d.NumberCounter, d.NumberPeriod)).ToListAsync(ct);
        }

        return found;
    }

    private async Task<Dictionary<string, string>> PatternsAsync(CancellationToken ct)
    {
        var own = await db.Set<NumberRange>().AsNoTracking().ToDictionaryAsync(r => r.RangeKey, r => r.Pattern, StringComparer.Ordinal, ct);
        return modules.AllContributions<NumberRangeDefinition>().DistinctBy(r => r.Key).ToDictionary(r => r.Key, r => own.GetValueOrDefault(r.Key) ?? r.DefaultPattern, StringComparer.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------- small parts

    /// <summary>Whether a document of the type books money: a bill or a receipt, ours or of a partner. An order to a supplier has a number from its issue too, but books nothing.</summary>
    private static bool Books(DocumentTypeDefinition type) => type is { ShowPrices: true, NumberAt: NumberAt.Issued } && (type.Direction == TaxDirection.Output || type.IsReceived || type.IsVoucher);

    private void Demand()
    {
        if (host.Actor is not { Channel: BizChannel.System, IsAdmin: true, CompanyId: not null })
        {
            throw new BizException(BizActor.ForbiddenCode, "kernel.Error.Forbidden");
        }
    }

    private string Table(string name) => "\"" + db.DatabaseSchema + "\".\"" + name + "\"";

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static T? Read<T>(string? json)
        where T : class =>
        DocumentService.Read<T>(json);
}
