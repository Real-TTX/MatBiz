using System.Security.Cryptography;
using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBiz.Kernel.Archive;

/// <summary>
/// Files issued invoices and credit notes in MatPaper as copies (C-07): one job per document and file (<see cref="ArchiveJob"/>), made by the event of the issue or
/// afterwards for a period, sent by <see cref="ArchiveWorker"/>. The files are the stored bytes, never drawn anew. Issuing never waits for MatPaper.
/// </summary>
/// <remarks>
/// Once: the unique row keeps a second event out; a worker takes a job for itself before it sends (<see cref="ArchiveJob.LeaseUntil"/>, longer than any sending lasts); and when an
/// answer got lost or the process died, the next attempt sends the same bytes, which MatPaper knows by their hash (<c>duplicate</c>) and answers with the number they have.
/// </remarks>
public sealed class ArchiveService
{
    /// <summary>The id of the list of jobs.</summary>
    public const string ListId = "kernel.archive.jobs";

    /// <summary>The page of that list.</summary>
    public const string ListPage = PaperConnectionService.Page + "/Jobs";

    /// <summary>The action of the entry in the history of a document.</summary>
    public const string FiledAction = "archive.filed";

    /// <summary>How often a job is tried by itself.</summary>
    public const int MaxAttempts = 10;

    /// <summary>The longest period filed afterwards in one go, in days.</summary>
    public const int MaxBackfillDays = 366;

    /// <summary>How long a worker has a job for itself.</summary>
    internal static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);

    /// <summary>How long a job waits when its module is off or the connection changed: no attempt.</summary>
    internal static readonly TimeSpan Rest = TimeSpan.FromMinutes(30);

    /// <summary>The error of a document that has no file stored.</summary>
    internal const string NoFile = "archive.Problem.NoFile";

    /// <summary>The error of a stored file whose bytes are not what its hash says.</summary>
    internal const string Damaged = "archive.Problem.Damaged";

    private static readonly TimeSpan[] Pauses =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1), TimeSpan.FromHours(3),
        TimeSpan.FromHours(6), TimeSpan.FromHours(12), TimeSpan.FromHours(24), TimeSpan.FromHours(24),
    ];

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly PaperConnectionService _connection;
    private readonly IPaperArchive _paper;
    private readonly IDocumentOutput _output;
    private readonly IDocumentTypes _types;
    private readonly IInvoiceReader _invoices;
    private readonly ICompanyReader _companies;
    private readonly IRecordLinks _links;
    private readonly IAuditLog _audit;
    private readonly ILogger<ArchiveService> _logger;

    internal ArchiveService(
        IBizHost host, KernelDbContext db, PaperConnectionService connection, IPaperArchive paper, IDocumentOutput output, IDocumentTypes types, IInvoiceReader invoices,
        ICompanyReader companies, IRecordLinks links, IAuditLog audit, ILogger<ArchiveService> logger)
    {
        _host = host;
        _db = db;
        _connection = connection;
        _paper = paper;
        _output = output;
        _types = types;
        _invoices = invoices;
        _companies = companies;
        _links = links;
        _audit = audit;
        _logger = logger;
    }

    private DateTime Now => _host.Clock.GetUtcNow().UtcDateTime;

    /// <summary>The pause after failed attempt <paramref name="attempt"/>.</summary>
    internal static TimeSpan PauseAfter(int attempt) => Pauses[Math.Clamp(attempt, 1, Pauses.Length) - 1];

    // ------------------------------------------------------------------------------------------------------------- jobs

    /// <summary>The event of an issue: a job per file of the document, while the company files. Never fails because of MatPaper; a second event changes nothing.</summary>
    internal async Task OnIssuedAsync(Guid documentId, CancellationToken ct)
    {
        if (await _connection.BindingAsync(ct) is { IsFiling: true })
        {
            await PlanAsync([documentId], null, ct);
        }
    }

    /// <summary>
    /// "Bisherige Belege ablegen": a job for every issued invoice and credit note of a period, both days included, that is not in the connected MatPaper yet.
    /// Returns how many files go on their way.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <see cref="ArchiveErrors.NotConnected"/>, <c>archive_off</c>: nothing is filed; <c>module_off</c>; at <c>from</c> or
    /// <c>to</c> <c>invalid</c>.</exception>
    public async Task<int> BackfillAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        _host.Actor.Demand(KernelRights.ArchiveManage);
        var binding = await RequireAsync(ct);
        if (!binding.IsFiling)
        {
            throw new BizException("archive_off", binding.CanWrite == false ? "archive.Error.ReadOnly" : "archive.Error.Off");
        }

        if (to < from)
        {
            throw new BizException("invalid", "archive.Error.Period") { Field = "to" };
        }

        if (to.DayNumber - from.DayNumber >= MaxBackfillDays)
        {
            throw new BizException("invalid", "archive.Error.LongPeriod") { Field = "from" };
        }

        if (!_invoices.Available)
        {
            throw new BizException("module_off", "modules.Error.Off");
        }

        var issued = await _invoices.IssuedAsync(from, to, InvoiceDateKind.InvoiceDate, ct);
        return await PlanAsync([.. issued.Select(i => i.Invoice.AppId)], binding.Target.Address, ct);
    }

    /// <summary>Tries a job at once and gives it its attempts back. One that is done stays as it is.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <see cref="ArchiveErrors.NotConnected"/>.</exception>
    public async Task<ArchiveJobDto> RetryAsync(Guid jobId, CancellationToken ct = default)
    {
        _host.Actor.Demand(KernelRights.ArchiveManage);
        await RequireAsync(ct);
        var now = Now;

        // in one command: a worker may be sending it right now, and keeps it for itself (LeaseUntil stays)
        await _db.Set<ArchiveJob>().Where(j => j.AppId == jobId && j.Status != ArchiveJobStatus.Done).ExecuteUpdateAsync(
            set => set.SetProperty(j => j.Status, ArchiveJobStatus.Pending).SetProperty(j => j.Attempts, 0).SetProperty(j => j.NextAttempt, now)
                .SetProperty(j => j.UpdateDate, now).SetProperty(j => j.Revision, j => j.Revision + 1),
            ct);
        var row = await _db.Set<ArchiveJob>().AsNoTracking().FirstOrDefaultAsync(j => j.AppId == jobId, ct) ?? throw new BizException("not_found", "archive.Error.JobNotFound");
        return ToDto(row);
    }

    // ------------------------------------------------------------------------------------------------------------- the list

    /// <summary>The jobs of the company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<ArchiveJobDto>> JobsAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _host.Actor.Demand(KernelRights.ArchiveRead);
        var page = await ListRunner.RunAsync(_db.Set<ArchiveJob>().AsNoTracking(), request, Spec(), j => j, ct);
        return new PageResult<ArchiveJobDto>([.. page.Items.Select(ToDto)], page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>What the list of jobs offers.</summary>
    public ListDefinitionDto ListDefinition() => Spec().Describe(_host.Actor.Language);

    /// <summary>How many wait and how many failed.</summary>
    internal async Task<(int Pending, int Failed)> CountAsync(CancellationToken ct)
    {
        var counts = await _db.Set<ArchiveJob>().Where(j => j.Status != ArchiveJobStatus.Done).GroupBy(j => j.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        return (counts.GetValueOrDefault(ArchiveJobStatus.Pending), counts.GetValueOrDefault(ArchiveJobStatus.Failed));
    }

    private static ListSpec<ArchiveJob> Spec() => new()
    {
        Id = ListId,
        Title = "archive.Jobs.Title",
        PageSize = 25,
        Search = (jobs, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return jobs.Where(j => EF.Functions.ILike(j.Number!, pattern, SqlLike.Escape));
        },
        Filters =
        [
            new FilterSpec<ArchiveJob>("status", "archive.Column.Status", [.. Enum.GetValues<ArchiveJobStatus>().Select(s => new FilterOptionDto(s.ToString(), "archive.JobStatus." + s))],
                (jobs, value) => Enum.TryParse<ArchiveJobStatus>(value, out var status) ? jobs.Where(j => j.Status == status) : jobs),
        ],
        Sorts =
        [
            SortSpec<ArchiveJob>.By("created", "archive.Column.Created", j => j.CreateDate),
            SortSpec<ArchiveJob>.By("number", "archive.Column.Document", j => j.Number),
        ],
        DefaultSort = "created",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("document", "archive.Column.Document", Fixed: true),
            new ColumnSpec("artifact", "archive.Column.Artifact"),
            new ColumnSpec("status", "archive.Column.Status"),
            new ColumnSpec("remote", "archive.Column.Remote"),
            new ColumnSpec("created", "archive.Column.Created"),
        ],
    };

    private ArchiveJobDto ToDto(ArchiveJob job)
    {
        var type = _types.Find(job.DocumentType)?.Definition;
        return new ArchiveJobDto
        {
            Id = job.AppId,
            DocumentId = job.DocumentId,
            DocumentType = job.DocumentType,
            DocumentTypeName = type is null ? job.DocumentType : Text.In(_host.Actor.Language, type.NameKey),
            Number = job.Number,
            Href = type is not null && _host.Actor.Has(type.ReadPermission) ? _links.HrefOf(new RecordRef(job.DocumentType, job.DocumentId)) : null,
            Artifact = job.Artifact,
            Status = job.Status,
            Attempts = job.Attempts,
            NextAttempt = job.Status == ArchiveJobStatus.Pending ? job.NextAttempt : null,
            RemoteId = job.RemoteId,
            RemoteStatus = job.RemoteStatus,
            Error = PaperSentences.Of(_host.Actor.Language, job.Error, job.ErrorDetail),
            Created = job.CreateDate,
            Changed = job.UpdateDate,
        };
    }

    // ------------------------------------------------------------------------------------------------------------- sending

    /// <summary>
    /// Sends up to <paramref name="most"/> due files of the company, the oldest first, until MatPaper is no use (<see cref="PaperPatience"/>); returns how many it tried.
    /// Nothing while the company does not file. What was not tried is not taken either and loses no attempt; what failed goes behind the others.
    /// </summary>
    internal async Task<int> RunDueAsync(int most, CancellationToken ct = default)
    {
        if (await _connection.BindingAsync(ct) is not { IsFiling: true })
        {
            return 0;
        }

        var now = Now;
        var due = await _db.Set<ArchiveJob>().AsNoTracking()
            .Where(j => j.Status == ArchiveJobStatus.Pending && j.NextAttempt <= now && (j.LeaseUntil == null || j.LeaseUntil <= now))
            .OrderBy(j => j.NextAttempt).ThenBy(j => j.Id).Select(j => j.Id).Take(most).ToListAsync(ct);
        var tried = 0;
        var patience = new PaperPatience(_host.Clock);
        foreach (var id in due)
        {
            if (patience.IsOver)
            {
                break;
            }

            if (await ClaimAsync(id, ct) is not { } job)
            {
                continue;
            }

            tried++;
            await DeliverAsync(job, patience, ct);
            _db.ChangeTracker.Clear();
        }

        return tried;
    }

    /// <summary>Takes a job for this worker alone and counts the attempt; null when another one was faster.</summary>
    private async Task<ArchiveJob?> ClaimAsync(long id, CancellationToken ct)
    {
        var now = Now;
        var until = now + Lease;
        var taken = await _db.Set<ArchiveJob>()
            .Where(j => j.Id == id && j.Status == ArchiveJobStatus.Pending && j.NextAttempt <= now && (j.LeaseUntil == null || j.LeaseUntil <= now))
            .ExecuteUpdateAsync(
                set => set.SetProperty(j => j.LeaseUntil, until).SetProperty(j => j.Attempts, j => j.Attempts + 1).SetProperty(j => j.UpdateDate, now)
                    .SetProperty(j => j.Revision, j => j.Revision + 1),
                ct);
        return taken == 1 ? await _db.Set<ArchiveJob>().FirstAsync(j => j.Id == id, ct) : null;
    }

    private async Task DeliverAsync(ArchiveJob job, PaperPatience patience, CancellationToken ct)
    {
        try
        {
            var file = job.Artifact == ArchiveArtifact.Xml ? await _output.XmlAsync(job.DocumentId, ct) : await _output.PdfAsync(job.DocumentId, ct);
            var hash = Convert.ToHexStringLower(SHA256.HashData(file.Content));
            var document = await _db.Set<Document>().AsNoTracking().FirstAsync(d => d.AppId == job.DocumentId, ct);
            if (hash != file.Sha256 || document.IssuedAt is null)
            {
                await GiveUpAsync(job, Damaged, null, ct);
                return;
            }

            // read anew for every file: the connection may have ended or changed since the last one
            if (await _connection.BindingAsync(ct) is not { IsFiling: true } binding)
            {
                await RestAsync(job, null, ct);
                return;
            }

            await NoteAsync(job, binding.Target.Address, hash, ct);
            var answer = await _paper.UploadAsync(binding.Target, new PaperUpload(file.FileName, file.ContentType, file.Content, await TitleAsync(document, ct))
            {
                Correspondent = document.ContactName,
                Type = binding.Type,
                Tag = binding.Tag,
                StorageLocation = binding.StorageLocation,
                Common = binding.Common,
            }, ct);
            patience.Answered();
            await SettleAsync(job, answer, ct);
        }
        catch (PaperException ex) when (ex.MayPass)
        {
            patience.Failed(ex.Problem);
            await PostponeAsync(job, PaperConnectionService.KeyOf(ex.Problem), ex.Words, ct);
        }
        catch (PaperException ex)
        {
            patience.Failed(ex.Problem);
            await GiveUpAsync(job, PaperConnectionService.KeyOf(ex.Problem), ex.Words, ct);
        }
        catch (BizConflictException)
        {
            // the row is gone, or it changed twice in a moment: its time runs out, and the next attempt finds the file over there
            _logger.LogInformation("The job {Job} changed while its file was on its way.", job.AppId);
        }
        catch (BizException ex) when (ex.Code == "module_off")
        {
            await RestAsync(job, ex.TextKey, ct);
        }
        catch (BizException ex)
        {
            _logger.LogWarning("The document {Document} has no file to send ({Code}).", job.DocumentId, ex.Code);
            await GiveUpAsync(job, NoFile, null, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // one file must not hold up the others
            _logger.LogError(ex, "Filing the document {Document} failed.", job.DocumentId);

            // the row in memory may say "filed" although that was never stored, with its event beside it: only what is stored counts
            _db.ChangeTracker.Clear();
            if (await _db.Set<ArchiveJob>().FirstOrDefaultAsync(j => j.Id == job.Id, ct) is { Status: ArchiveJobStatus.Pending } stored)
            {
                await PostponeAsync(stored, "archive.Problem.Unexpected", null, ct);
            }
        }
    }

    private async Task SettleAsync(ArchiveJob job, PaperUploadResult answer, CancellationToken ct)
    {
        job.RemoteStatus = answer.Status;
        if (answer.Status is not (PaperUploadResult.Created or PaperUploadResult.Duplicate))
        {
            await GiveUpAsync(job, "archive.Problem.Upload." + answer.Status, answer.Words, ct);
            return;
        }

        (job.Status, job.RemoteId, job.NextAttempt, job.LeaseUntil, job.Error, job.ErrorDetail) = (ArchiveJobStatus.Done, answer.Id, null, null, null, null);
        _db.Publish(ArchiveEvents.Filed, ArchiveEvents.Version, new ArchiveFiledEvent(
            job.AppId, job.DocumentId, job.DocumentType, job.Number, job.Artifact, job.RemoteId, answer.Status == PaperUploadResult.Duplicate));
        await SaveAsync(job, ct);
        await _audit.WriteAsync(FiledAction, new RecordRef(DocumentRecord.Type, job.DocumentId), Text.In(await LanguageAsync(ct), "archive.Audit.Filed", job.Artifact.ToString().ToUpperInvariant(), job.RemoteId!), ct);
    }

    private Task PostponeAsync(ArchiveJob job, string error, string? words, CancellationToken ct)
    {
        if (job.Attempts >= MaxAttempts)
        {
            return GiveUpAsync(job, error, words, ct);
        }

        (job.NextAttempt, job.LeaseUntil, job.Error, job.ErrorDetail) = (Now + PauseAfter(job.Attempts), null, error, words);
        return SaveAsync(job, ct);
    }

    private Task GiveUpAsync(ArchiveJob job, string error, string? words, CancellationToken ct)
    {
        (job.Status, job.NextAttempt, job.LeaseUntil, job.Error, job.ErrorDetail) = (ArchiveJobStatus.Failed, null, null, error, words);
        return SaveAsync(job, ct);
    }

    /// <summary>Nothing was asked, so nothing was tried: the job waits until its module or the connection is back.</summary>
    private Task RestAsync(ArchiveJob job, string? error, CancellationToken ct)
    {
        (job.NextAttempt, job.LeaseUntil, job.Attempts, job.Error, job.ErrorDetail) = (Now + Rest, null, Math.Max(0, job.Attempts - 1), error, null);
        return SaveAsync(job, ct);
    }

    /// <summary>
    /// Notes where the file goes and its hash before it is sent, in one command that touches nothing else, and reads the row anew: a wake-up since the job was taken
    /// ("Erneut versuchen", a new connection) has given it its attempts back.
    /// </summary>
    private async Task NoteAsync(ArchiveJob job, string server, string hash, CancellationToken ct)
    {
        await _db.Set<ArchiveJob>().Where(j => j.Id == job.Id).ExecuteUpdateAsync(
            set => set.SetProperty(j => j.Server, server).SetProperty(j => j.ContentHash, hash).SetProperty(j => j.Revision, j => j.Revision + 1), ct);
        await _db.Entry(job).ReloadAsync(ct);
    }

    /// <summary>
    /// Stores what came out. When somebody woke the job while its file was on its way ("Erneut versuchen", a new connection), a file that was filed counts all the same, else
    /// it would be sent once more for nothing; a failure says nothing any more: the job is only given back, to be tried at once.
    /// </summary>
    private async Task SaveAsync(ArchiveJob job, CancellationToken ct)
    {
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (BizConflictException)
        {
            var entry = _db.Entry(job);
            if (job.Status != ArchiveJobStatus.Done)
            {
                var lease = entry.Property(j => j.LeaseUntil).OriginalValue;
                var now = Now;
                entry.State = EntityState.Detached;
                await _db.Set<ArchiveJob>().Where(j => j.Id == job.Id && j.LeaseUntil == lease).ExecuteUpdateAsync(
                    set => set.SetProperty(j => j.LeaseUntil, (DateTime?)null).SetProperty(j => j.UpdateDate, now).SetProperty(j => j.Revision, j => j.Revision + 1), ct);
                return;
            }

            var stored = await entry.GetDatabaseValuesAsync(ct);
            if (stored is null)
            {
                throw;
            }

            entry.OriginalValues.SetValues(stored);
            await _db.SaveChangesAsync(ct);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>
    /// Makes the jobs the documents lack: the PDF, and the XML of an XRechnung (ZUGFeRD has it inside). What is there stays, unless it was filed in another MatPaper than
    /// <paramref name="address"/> or had failed (filing afterwards): then it goes once more. Returns how many files go on their way.
    /// </summary>
    private async Task<int> PlanAsync(IReadOnlyCollection<Guid> documentIds, string? address, CancellationToken ct)
    {
        var planned = 0;
        foreach (var ids in documentIds.Chunk(200))
        {
            var documents = await _db.Set<Document>().AsNoTracking().Where(d => ids.Contains(d.AppId) && d.IssuedAt != null)
                .Select(d => new { d.AppId, d.TypeId, d.Number }).ToListAsync(ct);
            var stored = await _db.Set<DocumentArtifact>().AsNoTracking()
                .Where(a => ids.Contains(a.DocumentAppId) && ((a.Kind == DocumentArtifactKind.Pdf && a.Profile == string.Empty) || (a.Kind == DocumentArtifactKind.Xml && a.Profile == EInvoiceFormats.XRechnungProfile)))
                .Select(a => new { a.DocumentAppId, a.Kind }).ToListAsync(ct);
            var there = await _db.Set<ArchiveJob>().Where(j => ids.Contains(j.DocumentId)).ToListAsync(ct);
            foreach (var document in documents)
            {
                foreach (var artifact in stored.Where(a => a.DocumentAppId == document.AppId).Select(a => a.Kind == DocumentArtifactKind.Xml ? ArchiveArtifact.Xml : ArchiveArtifact.Pdf).Order())
                {
                    planned += await PlanAsync(document.AppId, document.TypeId, document.Number, artifact, there.FirstOrDefault(j => j.DocumentId == document.AppId && j.Artifact == artifact), address, ct) ? 1 : 0;
                }
            }

            foreach (var entry in _db.ChangeTracker.Entries<ArchiveJob>().ToList())
            {
                entry.State = EntityState.Detached;
            }
        }

        return planned;
    }

    private async Task<bool> PlanAsync(Guid documentId, string typeId, string? number, ArchiveArtifact artifact, ArchiveJob? job, string? address, CancellationToken ct)
    {
        if (job is not null)
        {
            var again = address is not null && (job.Status == ArchiveJobStatus.Failed || (job.Status == ArchiveJobStatus.Done && job.Server != address));
            if (!again)
            {
                return false;
            }

            (job.Status, job.Attempts, job.NextAttempt, job.RemoteId, job.RemoteStatus, job.Error, job.ErrorDetail) = (ArchiveJobStatus.Pending, 0, Now, null, null, null, null);
        }
        else
        {
            job = new ArchiveJob { DocumentId = documentId, DocumentType = typeId, Number = number, Artifact = artifact, Status = ArchiveJobStatus.Pending, NextAttempt = Now };
            _db.Add(job);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is BizConflictException or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } })
        {
            // somebody else planned it at the same moment
            _db.Entry(job).State = EntityState.Detached;
            return false;
        }
    }

    private async Task<PaperBinding> RequireAsync(CancellationToken ct) =>
        await _connection.BindingAsync(ct) ?? throw new BizException(ArchiveErrors.NotConnected, "archive.Error.NotConnected");

    private async Task<string> LanguageAsync(CancellationToken ct) => (await _companies.CurrentAsync(ct)).Language;

    /// <summary>"Rechnung RE-2026-0042 · Klangwerk Kundenname", in the language of the company.</summary>
    private async Task<string> TitleAsync(Document document, CancellationToken ct)
    {
        var name = _types.Find(document.TypeId)?.Definition.NameKey is { } key ? Text.In(await LanguageAsync(ct), key) : document.TypeId;
        return $"{name} {document.Number}".Trim() + (string.IsNullOrWhiteSpace(document.ContactName) ? string.Empty : " \u00b7 " + document.ContactName.Trim());
    }
}

/// <summary>The sentence of a problem: ours, with MatPaper's own words as a quote.</summary>
internal static class PaperSentences
{
    public static string? Of(string language, string? key, string? words) =>
        key is null ? null : words is null ? Text.In(language, key) : Text.In(language, "archive.Problem.Quote", Text.In(language, key), words);
}
