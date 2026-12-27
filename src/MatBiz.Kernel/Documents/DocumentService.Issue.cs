using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// Transitions: the issue (in one transaction, with number and hash), cancelling, also with a counter document, and plain changes of the state.
/// </summary>
internal sealed partial class DocumentService
{
    public async Task<DocumentDto> TransitionAsync(Guid appId, string action, long? revision, string? reason = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        try
        {
            return await TakeAsync(appId, action, revision, reason, ct);
        }
        catch
        {
            // a refused transition leaves nothing behind: the caller may read and save again in this scope
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<DocumentDto> TakeAsync(Guid appId, string action, long? revision, string? reason, CancellationToken ct)
    {
        await using var transaction = await BeginAsync(ct);
        await LockAsync([appId], ct);
        var document = await LoadAsync(appId, tracking: true, ct) ?? throw NotFound();
        var type = Read(document.TypeId);
        if (type.IsReceived)
        {
            // a draft of a received paper may have been put to other orders while this one waited for its row (LinkSourcesAsync): now its links stand
            await LockAsync([appId], ct);
        }

        db.ExpectRevision(document, revision);
        var transition = Allowed(type, document).FirstOrDefault(t => t.Action == action)
            ?? throw new BizException("action_not_allowed", "doc.Error.ActionNotAllowed", action) { Field = "action" };
        Actor.Demand(type.PermissionOf(transition));
        // only an action that asks for a reason or offers one has it: the form of the editor sends its one field with every button
        reason = transition.RequiresReason || transition.OffersReason ? Clean(reason) : null;
        if (transition.RequiresReason && reason is null)
        {
            throw new BizException("required", "doc.Error.ReasonRequired") { Field = "reason" };
        }

        if (reason is { Length: > MaxReason })
        {
            throw new BizException("too_long", "doc.Error.TooLong", MaxReason) { Field = "reason" };
        }

        var issued = transition.Effect == DocumentEffect.Issue ? document : null;
        if (transition.Effect == DocumentEffect.Counter)
        {
            issued = await CounterAllAsync(document, type, new Taking(transition, reason), transaction.GetDbTransaction(), ct);
        }
        else
        {
            await CarryOutAsync(document, type, transition, reason, transaction.GetDbTransaction(), null, ct);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (issued is not null)
        {
            var name = types.Find(issued.TypeId)?.Definition.NameKey ?? type.NameKey;
            var (record, summary) = (new RecordRef(DocumentRecord.Type, issued.AppId), T("doc.Audit.Issued", T(name), issued.Number ?? string.Empty));
            await transaction.AfterAsync(() => audit.WriteAsync("issued", record, summary, ct));
        }

        return ToDto(document, type, []);
    }

    /// <summary>The transition of an original that is being taken back with a counter document, and the reason given with it.</summary>
    private sealed record Taking(DocumentTransition Transition, string? Reason);

    /// <summary>
    /// Takes back everything still open of <paramref name="original"/> (<see cref="DocumentEffect.Counter"/>): makes its counter document and issues it
    /// in the transaction that holds the original, which it cancels (<see cref="CancelWhenCounteredAsync"/>). A draft of a counter document would keep
    /// its pieces and hang in the air afterwards, so it has to be issued or deleted first.
    /// </summary>
    private async Task<Document> CounterAllAsync(Document original, DocumentTypeDefinition originalType, Taking taking, System.Data.Common.DbTransaction transaction, CancellationToken ct)
    {
        if (await db.Set<Document>().AsNoTracking().AnyAsync(d => d.CounterOfAppId == original.AppId && d.Phase == DocumentPhase.Draft, ct))
        {
            throw new BizException("counter_drafts", "doc.Error.CounterDrafts");
        }

        var type = Read(originalType.CounterTypeId ?? originalType.Id);
        Actor.Demand(type.IssuePermission);
        var counter = await NewCounterAsync(original, type, new CounterInput(), ct);
        db.Add(counter);
        await SaveWithLinksAsync(counter, type, [original.Id], DocumentLinkKind.Counter, ct);
        var issue = type.Flow.Transitions.First(t => t.Effect == DocumentEffect.Issue && t.From == counter.State);
        await CarryOutAsync(counter, type, issue, taking.Reason, transaction, taking, ct);
        return original.Phase == DocumentPhase.Cancelled
            ? counter
            : throw new InvalidOperationException($"The counter document of {original.AppId} left something open.");
    }

    /// <summary>
    /// Puts <paramref name="transition"/> onto <paramref name="document"/>, whose chain the transaction holds: effect, state, hash, the steps of the issue
    /// and the handler of the type; the issue of a counter document also changes its original (<paramref name="taking"/>: the transition that asked for it).
    /// Nothing is saved yet.
    /// </summary>
    private async Task CarryOutAsync(
        Document document,
        DocumentTypeDefinition type,
        DocumentTransition transition,
        string? reason,
        System.Data.Common.DbTransaction dbTransaction,
        Taking? taking,
        CancellationToken ct)
    {
        var now = host.Clock.GetUtcNow().UtcDateTime;
        IReadOnlyList<DocumentProblemDto> problems = [];
        if (transition.Effect == DocumentEffect.Issue)
        {
            problems = await IssueAsync(document, type, ct);
        }
        else if (transition.Effect == DocumentEffect.Cancel)
        {
            // also of a closed month (S-03): the document, its hash and the digest of the month stay, and the cancellation has its own day, person and reason
            document.Phase = DocumentPhase.Cancelled;
        }

        document.State = transition.To;
        document.StateChangedAt = now;
        document.StateReason = reason;
        if (transition.Effect == DocumentEffect.Issue)
        {
            document.ContentHash = DocumentHash.Compute(await HashContentAsync(document, ct));
        }

        var dto = ToDto(document, type, []);
        var connection = db.Database.GetDbConnection();
        if (transition.Effect == DocumentEffect.Issue)
        {
            // PDF and XML (V-07, V-08) and whatever else must exist with an issued document: a failure leaves a draft and the number unused
            var issue = new DocumentIssueContext(type, dto, connection, dbTransaction) { Paper = type.PaperPrices ? Priced(document, type, []) : dto };
            foreach (var step in RecordParts.Of<DocumentIssueStepDefinition>(modules, RequireCompany(), d => d.ModuleId))
            {
                await RecordParts.Make<IDocumentIssueStep>(services, step.Implementation).OnIssuingAsync(issue, ct);
            }
        }

        if (await HandleAsync(document, type, dto, transition, reason, connection, dbTransaction, null, ct, problems) is { Moved: { } moved })
        {
            document.State = moved;
        }

        if (transition.Effect == DocumentEffect.Issue && document.CounterOfAppId is { } original)
        {
            await CancelWhenCounteredAsync(original, document, taking, dbTransaction, ct);
        }
    }

    public async Task<DocumentDto> FollowAsync(Guid appId, Func<DocumentFollowContext, CancellationToken, Task> follow, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(follow);
        return (await FollowAsync([appId], (contexts, token) => follow(contexts[0], token), ct))[0];
    }

    public async Task<IReadOnlyList<DocumentDto>> FollowAsync(
        IReadOnlyList<Guid> appIds, Func<IReadOnlyList<DocumentFollowContext>, CancellationToken, Task> follow, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(appIds);
        ArgumentNullException.ThrowIfNull(follow);
        ArgumentOutOfRangeException.ThrowIfNotEqual(appIds.Distinct().Count(), appIds.Count);
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await LockAsync(appIds, ct);
            var followed = new List<(Document Document, DocumentTypeDefinition Type, DocumentFollowContext Context)>();
            foreach (var appId in appIds)
            {
                var document = await LoadAsync(appId, tracking: true, ct) ?? throw NotFound();
                var type = Write(document.TypeId);
                if (document.IssuedAt is null)
                {
                    throw new BizException("not_issued", "doc.Error.NotIssued");
                }

                followed.Add((document, type, new DocumentFollowContext(type, ToDto(document, type, []), db.Database.GetDbConnection(), transaction.GetDbTransaction(), db.Publish)));
            }

            await follow([.. followed.Select(f => f.Context)], ct);
            foreach (var (document, _, context) in followed)
            {
                Move(document, context.Moved, context.Changed);
            }

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return [.. followed.Select(f => ToDto(f.Document, f.Type, []))];
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>Gives <paramref name="document"/> the state its module named, if any; <paramref name="changed"/> raises its revision also without one.</summary>
    private void Move(Document document, string? state, bool changed)
    {
        if (state is not null && state != document.State)
        {
            document.State = state;
            document.StateChangedAt = host.Clock.GetUtcNow().UtcDateTime;
        }

        if (changed)
        {
            db.Entry(document).Property(nameof(Data.BizEntity.UpdateDate)).IsModified = true;
        }
    }

    /// <summary>
    /// The transitions open to <paramref name="document"/>. An issued counter document is final, whatever the flow of its type says: what it gave
    /// back may be ordered, delivered or billed again by then, so a mistake is repaired with a new document.
    /// </summary>
    private static IEnumerable<DocumentTransition> Allowed(DocumentTypeDefinition type, Document document) =>
        type.Flow.Allowed(document.State).Where(t => t.Effect is not (DocumentEffect.Cancel or DocumentEffect.Counter) || document.Kind == DocumentKind.Regular || document.Phase != DocumentPhase.Issued);

    /// <summary>
    /// The one lock rule of a chain: whoever makes a document from others, changes a draft, deletes it or changes the state of a document holds the
    /// rows of <paramref name="appIds"/> and of every document they go back to, originals of counter documents too, until the transaction ends;
    /// taken here in one go in the order of their database id, and read only then. Whoever touches the same pieces goes back to the same document, so
    /// one that takes, takes back or issues sees all or nothing of what another one does to pieces and money, an order is not cancelled while its
    /// bill is issued, a double click is refused by the revision before it takes a number, and no two wait for each other.
    /// </summary>
    /// <remarks>
    /// The statement finds the documents before their rows are locked. That is safe: a link is written with the document it leads to, from issued
    /// ones, and goes only with a draft, which nothing is made from, or when that draft is issued without a line of a delivery note
    /// (<see cref="LeaveUnusedGoodsAsync"/>). What a document takes pieces from is the same from its first moment on.
    /// </remarks>
    private async Task LockAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct)
    {
        var schema = "\"" + db.DatabaseSchema + "\".";
#pragma warning disable EF1003 // the schema is no input
        await db.Database.ExecuteSqlRawAsync(
            "WITH RECURSIVE chain AS (SELECT \"Id\" FROM " + schema + "\"Document\" WHERE \"AppId\" = ANY ({0}) AND \"CompanyId\" = {1}"
            + " UNION SELECT l.\"FromDocumentId\" FROM " + schema + "\"DocumentLink\" l JOIN chain ON l.\"ToDocumentId\" = chain.\"Id\")"
            + " SELECT 1 FROM " + schema + "\"Document\" WHERE \"Id\" = ANY (ARRAY(SELECT \"Id\" FROM chain)) ORDER BY \"Id\" FOR UPDATE",
            [appIds.ToArray(), RequireCompany()],
            ct);
#pragma warning restore EF1003
    }

    /// <summary>
    /// Fixes a draft: works it out again at <see cref="LineStage.Commit"/>, refuses while a problem blocks, takes the snapshot of the company,
    /// the number (gapless, in this transaction) and the date of the issue.
    /// </summary>
    /// <summary>The snapshot of the company at the issue: its master data and its default account.</summary>
    internal static DocumentSellerDto SellerOf(CompanyDto company)
    {
        var bank = company.DefaultBankAccount;
        return new DocumentSellerDto
        {
            Name = company.Name,
            NameLine2 = company.NameLine2,
            Manager = company.Manager,
            Street = company.Street,
            PostalCode = company.PostalCode,
            City = company.City,
            Country = company.Country,
            Email = company.Email,
            Phone = company.Phone,
            Website = company.Website,
            ContactName = company.ContactName,
            ContactPhone = company.ContactPhone,
            ContactEmail = company.ContactEmail,
            TaxNumber = company.TaxNumber,
            VatId = company.VatId,
            Register = company.Register,
            SmallBusiness = company.SmallBusiness,
            BankName = bank?.BankName,
            Iban = bank?.Iban,
            Bic = bank?.Bic,
            AccountHolder = bank?.AccountHolder,
        };
    }

    private async Task<IReadOnlyList<DocumentProblemDto>> IssueAsync(Document document, DocumentTypeDefinition type, CancellationToken ct)
    {
        if (document.IsFixed)
        {
            throw Issued();
        }

        // a cancellation cut down to a part before its issue takes back a part: what it is called, its event and its paper follow
        if (document.Kind == DocumentKind.Cancellation
            && document.CounterOfAppId is { } takenBack
            && await LoadAsync(takenBack, tracking: false, ct) is { } original
            && !await TakesBackTheRestAsync(original, document, ct))
        {
            document.Kind = DocumentKind.Correction;
        }

        await LeaveUnusedGoodsAsync(document, type, ct);
        if (type.SupplyDateAtIssue && document.SupplyDate is null)
        {
            // the day the tax was worked out for; a period with an end alone begins there at the latest
            document.SupplyDate = document.SupplyDateTo is { } until && until < document.DocumentDate ? until : document.DocumentDate;
        }

        // from here to the end of the transaction nobody closes the month; whether it is closed already says the calculation
        await db.HoldKeyAsync(Data.PeriodGuard.KeyOf(BookingDate(document, type) ?? document.DocumentDate), shared: true, ct);
        if (type.LateBookingField is not null)
        {
            // and not the one it is booked in when its own is closed already
            await db.HoldKeyAsync(Data.PeriodGuard.KeyOf(await services.GetRequiredService<ICompanyClock>().TodayAsync(ct)), shared: true, ct);
        }

        var problems = await ComputeAsync(document, type, LineStage.Commit, [], ct);
        var blocking = problems.Where(p => p.Blocking).ToList();
        if (blocking.Count > 0)
        {
            throw new DocumentProblemsException(blocking);
        }

        var company = await CompanyAsync(ct);
        document.Seller = Json(SellerOf(company));

        if (document.Number is null)
        {
            await TakeNumberAsync(document, (types.Find(document.TypeId)?.Definition ?? type).NumberRange, ct);
        }

        // the wording of the notes stays with the document: it holds without the module that worded them, and its hash covers it
        var notes = NotesOf(document, document.Language);
        document.TaxNotes = notes.Count == 0 ? null : Json(notes.Select(n => new StoredTaxNote(n.Key, document.Language, n.Text)).ToList());

        document.Phase = DocumentPhase.Issued;
        document.IssuedAt = host.Clock.GetUtcNow().UtcDateTime;
        document.IssuedBy = Actor.PersonId;
        return problems;
    }

    /// <summary>
    /// Tells the handler of the type, in the transaction; its events go to the outbox with the change. What it heard comes back (a state it named); null
    /// for a type without a handler.
    /// </summary>
    private async Task<DocumentTransitionContext?> HandleAsync(
        Document document,
        DocumentTypeDefinition type,
        DocumentDto dto,
        DocumentTransition transition,
        string? reason,
        System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction,
        DocumentDto? counter,
        CancellationToken ct,
        IReadOnlyList<DocumentProblemDto>? problems = null)
    {
        if (types.Find(type.Id)?.Handler is not { } handlerType)
        {
            return null;
        }

        var sources = await db.Set<DocumentLink>().AsNoTracking()
            .Where(l => l.ToDocumentId == document.Id && l.Kind == DocumentLinkKind.Successor)
            .Join(db.Set<Document>(), l => l.FromDocumentId, d => d.Id, (l, d) => d.AppId)
            .ToListAsync(ct);
        var handler = RecordParts.Make<IDocumentTypeHandler>(services, handlerType);
        var context = new DocumentTransitionContext(type, dto, transition, reason, sources, connection, transaction, db.Publish, counter)
        {
            ReadSource = (source, token) => SourceStateAsync(document, type, source, token),
            MoveSource = MoveSourceAsync,
            MoveCounter = document.CounterOfAppId is { } takenBack ? (other, state, token) => MoveCounterAsync(takenBack, other, state, token) : null,
            Problems = problems ?? [],
            NameSources = transition.Effect == DocumentEffect.Issue && type.IsReceived && document.Kind == DocumentKind.Regular
                ? (named, token) => NameSourcesAsync(document, type, named, checkRights: false, token)
                : null,
        };
        await (transition.Action == DocumentTransitionContext.CounterPartAction ? handler.OnPartCounteredAsync(context, ct) : handler.OnTransitionAsync(context, ct));
        return context;
    }

    /// <summary>Whether nothing of <paramref name="original"/> stands any more once <paramref name="counter"/> is issued, with those issued before.</summary>
    private async Task<bool> TakesBackTheRestAsync(Document original, Document counter, CancellationToken ct)
    {
        var items = original.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        var lineIds = items.Select(l => (Guid?)l.AppId).ToList();
        var issued = await db.Set<DocumentLine>().AsNoTracking()
            .Where(l => lineIds.Contains(l.SourceLineAppId) && l.Document!.Kind != DocumentKind.Regular && l.Document.Phase == DocumentPhase.Issued && l.DocumentId != counter.Id)
            .Select(l => new { l.SourceLineAppId, l.Quantity })
            .ToListAsync(ct);
        var takenBack = issued
            .Concat(counter.Lines.Where(l => l.SourceLineAppId is not null).Select(l => new { l.SourceLineAppId, l.Quantity }))
            .GroupBy(x => x.SourceLineAppId!.Value)
            .ToDictionary(g => g.Key, g => -g.Sum(x => x.Quantity));
        return items.All(l => takenBack.GetValueOrDefault(l.AppId) == l.Quantity);
    }

    /// <summary>
    /// After a counter document was issued: when the counter documents now take back every quantity of the original, the original is
    /// cancelled (phase <see cref="DocumentPhase.Cancelled"/>, the cancelled state of its type) and its handler hears it, as the transition
    /// <paramref name="taking"/> when one asked for it; of a part the handler hears too (<see cref="IDocumentTypeHandler.OnPartCounteredAsync"/>). The
    /// transition holds the row of the original, so two that take back the rest at the same moment count each other.
    /// </summary>
    private async Task CancelWhenCounteredAsync(Guid originalId, Document counter, Taking? taking, System.Data.Common.DbTransaction transaction, CancellationToken ct)
    {
        var original = await LoadAsync(originalId, tracking: true, ct);
        if (original is null || original.Phase != DocumentPhase.Issued)
        {
            return;
        }

        var type = types.Find(original.TypeId)?.Definition ?? throw NotFound();
        var from = original.State;
        var connection = db.Database.GetDbConnection();
        var counterDto = ToDto(counter, types.Find(counter.TypeId)?.Definition ?? throw NotFound(), []);
        if (!await TakesBackTheRestAsync(original, counter, ct))
        {
            var part = new DocumentTransition(DocumentTransitionContext.CounterPartAction, from, from);
            var heard = await HandleAsync(original, type, ToDto(original, type, []), part, null, connection, transaction, counterDto, ct);
            Move(original, heard?.Moved, heard?.Touched == true);
            return;
        }

        original.Phase = DocumentPhase.Cancelled;
        original.State = type.CancelledState ?? original.State;
        original.StateChangedAt = host.Clock.GetUtcNow().UtcDateTime;
        if (taking is not null)
        {
            original.StateReason = taking.Reason;
        }

        var transition = taking?.Transition ?? new DocumentTransition(DocumentTransitionContext.CounterAction, from, original.State, DocumentEffect.Cancel);
        await HandleAsync(original, type, ToDto(original, type, []), transition, taking?.Reason, connection, transaction, counterDto, ct);
    }
}

/// <summary>An issue refused because of blocking problems: the API answers <c>422 document_problems</c>, a page shows <see cref="Problems"/>.</summary>
public sealed class DocumentProblemsException : BizException
{
    /// <summary>The issue is refused because of <paramref name="problems"/>.</summary>
    public DocumentProblemsException(IReadOnlyList<DocumentProblemDto> problems)
        : base("document_problems", "doc.Error.Problems", problems.Count, problems.Count > 0 ? problems[0].Text : string.Empty)
    {
        Problems = problems;
        Field = problems.Count > 0 ? problems[0].Field : null;
    }

    /// <summary>The blocking problems.</summary>
    public IReadOnlyList<DocumentProblemDto> Problems { get; }
}
