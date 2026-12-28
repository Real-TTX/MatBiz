using System.Collections.Concurrent;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBiz.Kernel.Archive;

/// <summary>
/// Which companies fetch right now, for the process: a second click does not do the work twice. And which documents failed, the one that waits longest first: they come last in
/// the next run, in this order, so that files that always fail keep neither the newer ones out nor those that failed once.
/// </summary>
internal sealed class PaperPulls
{
    private readonly ConcurrentDictionary<long, byte> _running = new();

    public bool Begin(long companyId) => _running.TryAdd(companyId, 0);

    public void End(long companyId) => _running.TryRemove(companyId, out _);

    private readonly ConcurrentDictionary<long, IReadOnlyList<long>> _failed = new();

    public IReadOnlyList<long> Failed(long companyId) => _failed.GetValueOrDefault(companyId) ?? [];

    public void Remember(long companyId, IReadOnlyList<long> failed) => _failed[companyId] = failed;
}

/// <summary>
/// The receipts that are marked for MatBiz in MatPaper (C-07, after MatBill's <c>PaperSyncService</c>): fetched with their file into a list of their own
/// (<see cref="PaperReceipt"/>), where a person decides. Nothing is ever deleted, and a list that could not be read whole changes nothing. What comes from there is
/// untrusted: the file goes through <see cref="IFiles"/> like every upload and is read by nobody but the module that takes it (<see cref="IReceiptTaker"/>).
/// </summary>
/// <remarks>
/// What MatBiz filed itself, for whichever of its companies, carries the same tag as a rule and never comes back as a receipt: it is known by its number over there and by its
/// hash. A number alone proves nothing: a MatPaper that was restored or set up anew gives its numbers out again.
/// </remarks>
public sealed class PaperReceiptService
{
    /// <summary>The id of the list.</summary>
    public const string ListId = "kernel.archive.receipts";

    /// <summary>The page of the list.</summary>
    public const string ListPage = PaperConnectionService.Page + "/Receipts";

    /// <summary>What the fetched files are for (<c>IFiles.SaveAsync</c>).</summary>
    public const string FilePurpose = "receipt";

    /// <summary>The most problems a run names; the others are counted.</summary>
    private const int MaxProblems = 10;

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly PaperConnectionService _connection;
    private readonly IPaperArchive _paper;
    private readonly FileService _files;
    private readonly Files.FileOptions _options;
    private readonly IReceiptTaker _taker;
    private readonly IRecordLinks _links;
    private readonly IDocumentTypes _types;
    private readonly PaperPulls _pulls;
    private readonly ILogger<PaperReceiptService> _logger;

    internal PaperReceiptService(
        IBizHost host, KernelDbContext db, PaperConnectionService connection, IPaperArchive paper, FileService files, Files.FileOptions options, IReceiptTaker taker, IRecordLinks links,
        IDocumentTypes types, PaperPulls pulls, ILogger<PaperReceiptService> logger)
    {
        _host = host;
        _db = db;
        _connection = connection;
        _paper = paper;
        _files = files;
        _options = options;
        _taker = taker;
        _links = links;
        _types = types;
        _pulls = pulls;
        _logger = logger;
    }

    /// <summary>Whether the one who acts can have a draft made of a receipt.</summary>
    public bool CanTake => _host.Actor.Has(KernelRights.ArchiveManage) && _taker.CanTake;

    // ------------------------------------------------------------------------------------------------------------- the list

    /// <summary>The fetched receipts of the company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<PaperReceiptDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _host.Actor.Demand(KernelRights.ArchiveRead);
        var page = await ListRunner.RunAsync(_db.Set<PaperReceipt>().AsNoTracking(), request, Spec(), r => r, ct);
        return new PageResult<PaperReceiptDto>([.. page.Items.Select(ToDto)], page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>What the list offers.</summary>
    public ListDefinitionDto ListDefinition() => Spec().Describe(_host.Actor.Language);

    /// <summary>The file of a receipt; null when its bytes are gone.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<FileContent?> OpenFileAsync(Guid id, CancellationToken ct = default)
    {
        _host.Actor.Demand(KernelRights.ArchiveRead);
        var fileId = await _db.Set<PaperReceipt>().Where(r => r.AppId == id).Select(r => (Guid?)r.FileId).FirstOrDefaultAsync(ct) ?? throw NotFound();
        return await _files.OpenAsync(fileId, ct);
    }

    /// <summary>"Erledigt", "Zurückstellen", or back to new.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>invalid</c>: no status a person chooses.</exception>
    /// <exception cref="BizConflictException">It changed since <paramref name="revision"/>.</exception>
    public async Task<PaperReceiptDto> SetStatusAsync(Guid id, PaperReceiptStatus status, long? revision = null, CancellationToken ct = default)
    {
        _host.Actor.Demand(KernelRights.ArchiveManage);
        if (status is not (PaperReceiptStatus.New or PaperReceiptStatus.Done or PaperReceiptStatus.Postponed))
        {
            throw new BizException("invalid", "archive.Error.Status") { Field = "status" };
        }

        var row = await FindAsync(id, ct);
        _db.ExpectRevision(row, revision);
        if (row.Status == PaperReceiptStatus.Gone)
        {
            // it stays gone over there; what was decided holds when it is marked again
            row.StatusBefore = status;
        }
        else
        {
            row.Status = status;
        }

        await _db.SaveChangesAsync(ct);
        return ToDto(row);
    }

    /// <summary>"Als Eingangsrechnung erfassen": the module that can makes a draft of the file. The same file again gives the draft it has, or a new one when that is gone.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <see cref="ArchiveErrors.NoTaker"/>, and what the module says of the file.</exception>
    /// <exception cref="BizConflictException">Another file came under the receipt meanwhile.</exception>
    public async Task<PaperReceiptDto> TakeAsync(Guid id, CancellationToken ct = default)
    {
        _host.Actor.Demand(KernelRights.ArchiveManage);
        var seen = await _db.Set<PaperReceipt>().AsNoTracking().FirstOrDefaultAsync(r => r.AppId == id, ct) ?? throw NotFound();
        if (!_taker.CanTake)
        {
            throw new BizException(ArchiveErrors.NoTaker, "archive.Error.NoTaker");
        }

        var taken = await _taker.TakeAsync(seen.FileId, FactsOf(seen), ct);

        // read only now: the module works in the same context and clears it when its save is refused (the same file came in at this moment), and reading a file takes time
        var row = await FindAsync(id, ct);
        if (row.FileId != seen.FileId)
        {
            throw new BizConflictException(row.Revision);
        }

        (row.TakenType, row.TakenId) = (taken.Record.Type, taken.Record.Id);
        if (row.Status == PaperReceiptStatus.Gone)
        {
            row.StatusBefore = PaperReceiptStatus.Taken;
        }
        else
        {
            row.Status = PaperReceiptStatus.Taken;
        }

        await _db.SaveChangesAsync(ct);
        return ToDto(row);
    }

    /// <summary>The document <paramref name="documentId"/> is gone: no receipt leads to it any more, and one that was captured with it waits for a decision again.</summary>
    internal async Task OnDeletedAsync(Guid documentId, CancellationToken ct)
    {
        foreach (var row in await _db.Set<PaperReceipt>().Where(r => r.TakenId == documentId).ToListAsync(ct))
        {
            (row.TakenType, row.TakenId) = (null, null);
            row.Status = row.Status == PaperReceiptStatus.Taken ? PaperReceiptStatus.New : row.Status;
            row.StatusBefore = row.StatusBefore == PaperReceiptStatus.Taken ? PaperReceiptStatus.New : row.StatusBefore;
        }

        await _db.SaveChangesAsync(ct);
    }

    /// <summary>How many wait for a decision; 0 while the company is not connected.</summary>
    internal async Task<int> OpenCountAsync(CancellationToken ct) =>
        await _connection.IsConnectedAsync(ct) ? await CountOpenAsync(_db, ct) : 0;

    /// <summary>How many receipts of the company wait for a decision.</summary>
    internal static Task<int> CountOpenAsync(KernelDbContext db, CancellationToken ct) =>
        db.Set<PaperReceipt>().CountAsync(r => r.Status == PaperReceiptStatus.New || r.Status == PaperReceiptStatus.Changed, ct);

    // ------------------------------------------------------------------------------------------------------------- fetching

    /// <summary>What the last fetching did; null for none yet.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PullResultDto?> LastPullAsync(CancellationToken ct = default)
    {
        _host.Actor.Demand(KernelRights.ArchiveRead);
        return await LastAsync(ct);
    }

    /// <summary>Fetches the marked documents now.</summary>
    /// <returns>What it did; not <see cref="PullResultDto.Complete"/> when the list could not be read, then nothing changed, or when it stopped early, then nothing is marked as gone.</returns>
    /// <exception cref="BizException"><c>forbidden</c>, <see cref="ArchiveErrors.NotConnected"/>, <c>archive_no_tag</c>, <c>busy</c>: it is running already.</exception>
    public async Task<PullResultDto> PullAsync(CancellationToken ct = default)
    {
        _host.Actor.Demand(KernelRights.ArchiveManage);
        var binding = await _connection.BindingAsync(ct) ?? throw new BizException(ArchiveErrors.NotConnected, "archive.Error.NotConnected");
        if (binding.PullTag is not { } tag)
        {
            // without a tag every document of the person would come
            throw new BizException("archive_no_tag", "archive.Error.NoTag");
        }

        var companyId = _host.Actor.CompanyId!.Value;
        if (!_pulls.Begin(companyId))
        {
            throw new BizException("busy", "archive.Error.Pulling");
        }

        try
        {
            var result = await RunAsync(binding, tag, ct);
            await _connection.RememberPullAsync(JsonSerializer.Serialize(result, BizJson.Options), ct);
            return result;
        }
        finally
        {
            _pulls.End(companyId);
        }
    }

    /// <summary>
    /// Fetches when the time the company chose has passed since the last run; after a run that did not come to its end, or in which a file failed for the first time as if
    /// MatPaper were away, an hour is enough, so that a short outage does not cost a week. True when it ran.
    /// </summary>
    internal async Task<bool> PullIfDueAsync(CancellationToken ct = default)
    {
        if (await _connection.BindingAsync(ct) is not { PullHours: > 0, PullTag: not null } binding
            || (await LastAsync(ct) is { } last && last.At.AddHours(last.Complete && !last.Again ? binding.PullHours : Math.Min(binding.PullHours, 1)) > _host.Clock.GetUtcNow()))
        {
            return false;
        }

        try
        {
            await PullAsync(ct);
            return true;
        }
        catch (BizException ex) when (ex.Code == "busy")
        {
            return false;
        }
    }

    private async Task<PullResultDto?> LastAsync(CancellationToken ct)
    {
        try
        {
            return await _connection.LastPullAsync(ct) is { } json ? JsonSerializer.Deserialize<PullResultDto>(json, BizJson.Options) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<PullResultDto> RunAsync(PaperBinding binding, string tag, CancellationToken ct)
    {
        var target = binding.Target;
        var result = new PullResultDto(_host.Clock.GetUtcNow(), 0, 0, 0, 0);
        IReadOnlyList<PaperDocument> documents;
        try
        {
            documents = await _paper.DocumentsAsync(target, tag, binding.PullType, ct);
        }
        catch (PaperException ex)
        {
            var sentence = ex.Field switch
            {
                "tag" => Text.In(_host.Actor.Language, "archive.Error.TagUnknown", tag),
                "type" => Text.In(_host.Actor.Language, "archive.Error.TypeUnknown", binding.PullType ?? string.Empty),
                _ => PaperSentences.Of(_host.Actor.Language, PaperConnectionService.KeyOf(ex.Problem), ex.Words)!,
            };
            return result with { Complete = false, Problems = [sentence] };
        }

        var companyId = _host.Actor.CompanyId!.Value;
        var known = await _db.Set<PaperReceipt>().AsNoTracking().Where(r => r.Server == target.Address).ToDictionaryAsync(r => r.RemoteId, ct);
        var own = await OwnAsync(target, [.. documents.Where(d => known.GetValueOrDefault(d.Id) is not { } receipt || IsAnother(receipt, d))], ct);
        documents = [.. documents.Where(d => !own.Contains(d.Id))];
        var problems = new List<string>();
        var (added, changed, gone) = (0, 0, 0);
        var failedBefore = _pulls.Failed(companyId);
        var places = failedBefore.Select((id, place) => (id, place)).ToDictionary(p => p.id, p => p.place);
        var asked = new HashSet<long>();
        var failed = new List<long>();
        var isAgain = false;
        var patience = new PaperPatience(_host.Clock);

        // one MatPaper has not read yet has neither hash nor facts: the next run takes it, and it is marked all the same
        foreach (var document in documents.Where(d => !d.IsUnread).OrderBy(d => places.GetValueOrDefault(d.Id, -1)))
        {
            if (patience.IsOver)
            {
                // what was not asked for this time goes before what failed just now
                _pulls.Remember(companyId, [.. failedBefore.Where(id => !asked.Contains(id)), .. failed]);
                return result with
                {
                    Found = documents.Count, Added = added, Changed = changed, Complete = false, Problems = [.. Shortened(problems), Text.In(_host.Actor.Language, "archive.Pull.Stopped")],
                };
            }

            if (!await _connection.HoldsAsync(target, ct))
            {
                // the connection ended or changed meanwhile: the rest is none of its business any more, and nothing says what is gone
                return result with { Found = documents.Count, Added = added, Changed = changed, Complete = false, Problems = [Text.In(_host.Actor.Language, "archive.Error.ConnectionChanged")] };
            }

            asked.Add(document.Id);
            try
            {
                switch (await TakeInAsync(target, document, known.GetValueOrDefault(document.Id), patience, ct))
                {
                    case Step.Added: added++; break;
                    case Step.Changed: changed++; break;
                    default: break;
                }
            }
            catch (PaperException ex)
            {
                patience.Failed(ex.Problem);
                failed.Add(document.Id);
                isAgain |= PaperPatience.IsAway(ex.Problem) && !places.ContainsKey(document.Id);
                problems.Add(Problem(document, PaperSentences.Of(_host.Actor.Language, PaperConnectionService.KeyOf(ex.Problem), ex.Words)!));
            }
            catch (BizConflictException)
            {
                // somebody decided about it at this moment: the next run sees it again
                _logger.LogInformation("The receipt {Document} changed while it was fetched.", document.Id);
            }
            catch (BizException ex)
            {
                // a kind or a size of file MatBiz does not take; the next one may be fine
                problems.Add(Problem(document, Text.In(_host.Actor.Language, ex.TextKey, [.. ex.Args])));
            }

            _db.ChangeTracker.Clear();
        }

        _pulls.Remember(companyId, failed);
        var marked = documents.Select(d => d.Id).ToHashSet();
        foreach (var receipt in known.Values.Where(r => !marked.Contains(r.RemoteId) && r.Status != PaperReceiptStatus.Gone))
        {
            gone += await MarkGoneAsync(receipt.Id, ct) ? 1 : 0;
        }

        return result with { Found = documents.Count, Added = added, Changed = changed, Gone = gone, Again = isAgain, Problems = Shortened(problems) };
    }

    private List<string> Shortened(List<string> problems) =>
        problems.Count <= MaxProblems ? problems : [.. problems.Take(MaxProblems), Text.In(_host.Actor.Language, "archive.Pull.More", problems.Count - MaxProblems)];

    private enum Step
    {
        None,
        Added,
        Changed,
    }

    /// <summary>
    /// Which of the documents are ours: filed by a job of any company of this MatBiz (its number, or the hash noted before the file was sent), or the stored file of a document
    /// of this company. The files of other companies do not count: an invoice one of them issued to this company is a receipt here. A job sent to another address counts when its
    /// company is connected to this one now (the MatPaper got a new address) and both number and hash are the same: MatPapers of their own give out the same numbers.
    /// </summary>
    private async Task<HashSet<long>> OwnAsync(PaperTarget target, List<PaperDocument> documents, CancellationToken ct)
    {
        var own = new HashSet<long>();
        foreach (var part in documents.Chunk(500))
        {
            var ids = part.Select(d => d.Id).ToArray();
            var hashes = part.Select(d => d.ContentHash).OfType<string>().Distinct().ToArray();

            // companies may share a MatPaper and its tag: one look across them, only at what went to this MatPaper, and only its numbers and hashes come back
            const string sql = """
                SELECT j."RemoteId", j."ContentHash", j."Server" = {0} AS "IsHere" FROM "<schema>"."ArchiveJob" j
                WHERE (j."Server" = {0} AND (j."RemoteId" = ANY({1}) OR j."ContentHash" = ANY({2})))
                   OR (j."RemoteId" = ANY({1}) AND j."ContentHash" = ANY({2}) AND EXISTS (SELECT 1 FROM "<schema>"."Setting" s
                       WHERE s."CompanyId" = j."CompanyId" AND s."ModuleId" = {3} AND s."Key" = {4} AND s."Value" = {0}))
                """;
#pragma warning disable EF1003 // the schema is the host's fixed layout (BizDataOptions), never input; the values go as parameters
            var filed = await _db.Database
                .SqlQueryRaw<Filed>(sql.Replace("<schema>", _db.DatabaseSchema, StringComparison.Ordinal), target.Address, ids, hashes, KernelManifest.ModuleId, PaperSettings.Address)
                .ToListAsync(ct);
#pragma warning restore EF1003
            var stored = await _db.Set<DocumentArtifact>().AsNoTracking()
                .Where(a => a.Kind != DocumentArtifactKind.PrintModel && hashes.Contains(a.Sha256)).Select(a => a.Sha256).ToListAsync(ct);
            own.UnionWith(part.Where(d => filed.Any(f => f.IsHere && f.RemoteId == d.Id && (f.ContentHash is null || d.ContentHash is null))).Select(d => d.Id));
            own.UnionWith(part.Where(d => d.ContentHash is { } hash && (stored.Contains(hash) || filed.Any(f => f.ContentHash == hash && (f.IsHere || f.RemoteId == d.Id)))).Select(d => d.Id));
        }

        return own;
    }

    /// <summary>What <see cref="OwnAsync"/> reads of the jobs of all companies, and nothing else of them.</summary>
    private sealed record Filed(long? RemoteId, string? ContentHash, bool IsHere);

    /// <summary>Whether another document has the number of the receipt now: MatPaper never replaces the file of a document, so two hashes are two documents.</summary>
    private static bool IsAnother(PaperReceipt receipt, PaperDocument document) => receipt.ContentHash is { } before && document.ContentHash is { } now && before != now;

    private async Task<Step> TakeInAsync(PaperTarget target, PaperDocument document, PaperReceipt? known, PaperPatience patience, CancellationToken ct)
    {
        if (known is null)
        {
            if (await MovedAsync(target, document, ct) is not { } moved)
            {
                return await AddAsync(target, document, patience, ct) ? Step.Added : Step.None;
            }

            known = moved;
        }

        var isBack = known.Status == PaperReceiptStatus.Gone;
        var isAnother = IsAnother(known, document);
        if (!isBack && !isAnother && known.Server == target.Address && known.RemoteModified == document.Modified)
        {
            return Step.None;
        }

        var row = await _db.Set<PaperReceipt>().FirstAsync(r => r.Id == known.Id, ct);
        _db.ExpectRevision(row, known.Revision);
        var facts = JsonSerializer.Serialize(document.Facts, BizJson.Options);
        var isOther = document.Facts != FactsOf(row) || document.ContentHash != row.ContentHash;
        var status = isBack ? row.StatusBefore ?? PaperReceiptStatus.New : row.Status;
        var isChanged = isAnother || (isOther && status is not (PaperReceiptStatus.New or PaperReceiptStatus.Changed));
        StoredFile? file = null;
        if (document.ContentHash != row.ContentHash)
        {
            file = await FetchAsync(target, document, patience, ct);
            _db.Add(file);
            (row.FileId, row.FileName, row.ContentHash) = (file.AppId, file.FileName, document.ContentHash);
        }

        if (isAnother)
        {
            // what was made of the document before has nothing to do with this one
            (row.TakenType, row.TakenId) = (null, null);
        }

        (row.Server, row.RemoteModified, row.Title, row.Correspondent, row.DocumentDate, row.Gross, row.Facts) =
            (target.Address, document.Modified, document.Title, document.Facts.Correspondent, document.Facts.Date, document.Facts.Gross, facts);
        (row.Status, row.StatusBefore) = (isChanged ? PaperReceiptStatus.Changed : status, null);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch when (file is not null)
        {
            await _files.ForgetAsync(file);
            throw;
        }

        return isChanged ? Step.Changed : Step.None;
    }

    /// <summary>The receipt of the same document from before the company entered another address for the same MatPaper: the same number and the same file.</summary>
    private Task<PaperReceipt?> MovedAsync(PaperTarget target, PaperDocument document, CancellationToken ct) => document.ContentHash is not { } hash
        ? Task.FromResult<PaperReceipt?>(null)
        : _db.Set<PaperReceipt>().AsNoTracking().OrderByDescending(r => r.Id).FirstOrDefaultAsync(r => r.Server != target.Address && r.RemoteId == document.Id && r.ContentHash == hash, ct);

    private async Task<bool> AddAsync(PaperTarget target, PaperDocument document, PaperPatience patience, CancellationToken ct)
    {
        var file = await FetchAsync(target, document, patience, ct);
        var row = new PaperReceipt
        {
            AppId = Guid.CreateVersion7(),
            Server = target.Address,
            RemoteId = document.Id,
            RemoteModified = document.Modified,
            Title = document.Title,
            Correspondent = document.Facts.Correspondent,
            DocumentDate = document.Facts.Date,
            Gross = document.Facts.Gross,
            FileId = file.AppId,
            FileName = file.FileName,
            ContentHash = document.ContentHash,
            Facts = JsonSerializer.Serialize(document.Facts, BizJson.Options),
            Status = PaperReceiptStatus.New,
        };
        try
        {
            // the file and the receipt together: neither is there without the other
            _db.Add(file);
            _db.Add(row);
            _db.Publish(ArchiveEvents.ReceiptReceived, ArchiveEvents.Version, new ArchiveReceiptEvent(row.AppId, file.AppId, row.RemoteId, row.Title, document.Facts));
            await _db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex)
        {
            await _files.ForgetAsync(file);
            if (ex is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } })
            {
                // another run fetched it at the same moment
                return false;
            }

            throw;
        }
    }

    /// <summary>
    /// The file as MatBiz keeps it: the XML of an XRechnung (it is the invoice, the file over there only a picture of it), else the file. When MatPaper cannot give the XML the
    /// picture never stands in for it (<see cref="PaperProblem.XmlMissing"/>): it may be there again a moment later, and nobody would fetch it then.
    /// </summary>
    private async Task<StoredFile> FetchAsync(PaperTarget target, PaperDocument document, PaperPatience patience, CancellationToken ct)
    {
        var file = await _paper.FileAsync(target, document.Id, document.HasXml, _options.MaxBytes, ct);
        patience.Answered();
        var name = file.FileName.Length > 0 ? file.FileName : document.FileName ?? string.Empty;
        if (document.HasXml && !name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            name = Path.ChangeExtension(name.Length > 0 ? name : document.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), ".xml");
        }

        return await _files.StoreAsync(new FileUpload(name, file.Content.LongLength, new MemoryStream(file.Content, writable: false)), FilePurpose, ct);
    }

    private async Task<bool> MarkGoneAsync(long id, CancellationToken ct)
    {
        var row = await _db.Set<PaperReceipt>().FirstAsync(r => r.Id == id, ct);
        if (row.Status == PaperReceiptStatus.Gone)
        {
            return false;
        }

        (row.StatusBefore, row.Status) = (row.Status, PaperReceiptStatus.Gone);
        try
        {
            await _db.SaveChangesAsync(ct);
            return true;
        }
        catch (BizConflictException)
        {
            // decided at this moment: the next run marks it
            return false;
        }
        finally
        {
            _db.ChangeTracker.Clear();
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private static string Problem(PaperDocument document, string sentence) => $"{document.Title}: {sentence}";

    private async Task<PaperReceipt> FindAsync(Guid id, CancellationToken ct) => await _db.Set<PaperReceipt>().FirstOrDefaultAsync(r => r.AppId == id, ct) ?? throw NotFound();

    private static BizException NotFound() => new("not_found", "archive.Error.ReceiptNotFound");

    private static ReceiptFactsDto FactsOf(PaperReceipt row) => JsonSerializer.Deserialize<ReceiptFactsDto>(row.Facts, BizJson.Options) ?? new ReceiptFactsDto();

    private PaperReceiptDto ToDto(PaperReceipt row)
    {
        var record = row is { TakenType: { } type, TakenId: { } id } ? new RecordRef(type, id) : null;
        return new PaperReceiptDto
        {
            Id = row.AppId,
            RemoteId = row.RemoteId,
            Title = row.Title,
            Correspondent = row.Correspondent,
            DocumentDate = row.DocumentDate,
            Facts = FactsOf(row),
            Status = row.Status,
            FileId = row.FileId,
            FileName = row.FileName,
            TakenRecord = record,
            TakenHref = record is not null && _types.Find(record.Type)?.Definition is { } kind && _host.Actor.Has(kind.ReadPermission) ? _links.HrefOf(record) : null,
            Received = row.CreateDate,
            Revision = row.Revision,
        };
    }

    private static ListSpec<PaperReceipt> Spec() => new()
    {
        Id = ListId,
        Title = "archive.Receipts.Title",
        PageSize = 25,
        Search = (receipts, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return receipts.Where(r => EF.Functions.ILike(r.Title, pattern, SqlLike.Escape) || EF.Functions.ILike(r.Correspondent!, pattern, SqlLike.Escape));
        },
        Filters =
        [
            new FilterSpec<PaperReceipt>("status", "archive.Column.Status", [.. Enum.GetValues<PaperReceiptStatus>().Select(s => new FilterOptionDto(s.ToString(), "archive.ReceiptStatus." + s))],
                (receipts, value) => Enum.TryParse<PaperReceiptStatus>(value, out var status) ? receipts.Where(r => r.Status == status) : receipts),
        ],
        Sorts =
        [
            SortSpec<PaperReceipt>.By("received", "archive.Column.Received", r => r.CreateDate),
            SortSpec<PaperReceipt>.By("date", "archive.Column.Date", r => r.DocumentDate),
            SortSpec<PaperReceipt>.By("title", "archive.Column.Title", r => r.Title),
            SortSpec<PaperReceipt>.By("amount", "archive.Column.Amount", r => r.Gross),
        ],
        DefaultSort = "received",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("title", "archive.Column.Title", Fixed: true),
            new ColumnSpec("correspondent", "archive.Column.Correspondent"),
            new ColumnSpec("date", "archive.Column.Date"),
            new ColumnSpec("amount", "archive.Column.Amount", Numeric: true),
            new ColumnSpec("status", "archive.Column.Status"),
            new ColumnSpec("received", "archive.Column.Received", Visible: false),
        ],
    };
}
