using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MatBiz.Kernel.Documents;

/// <summary>Transitions: the issue (in one transaction, with number and hash), cancelling, and plain changes of the state.</summary>
internal sealed partial class DocumentService
{
    public async Task<DocumentDto> TransitionAsync(Guid appId, string action, long? revision, string? reason = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockAsync([appId], ct);
        var document = await LoadAsync(appId, tracking: true, ct) ?? throw NotFound();
        var type = Read(document.TypeId);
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

        var now = host.Clock.GetUtcNow().UtcDateTime;
        if (transition.Effect == DocumentEffect.Issue)
        {
            await IssueAsync(document, type, ct);
        }
        else if (transition.Effect == DocumentEffect.Cancel)
        {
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
        var dbTransaction = transaction.GetDbTransaction();
        if (transition.Effect == DocumentEffect.Issue)
        {
            // PDF and XML (V-07, V-08) and whatever else must exist with an issued document: a failure leaves a draft and the number unused
            foreach (var step in RecordParts.Of<DocumentIssueStepDefinition>(modules, RequireCompany(), d => d.ModuleId))
            {
                await RecordParts.Make<IDocumentIssueStep>(services, step.Implementation).OnIssuingAsync(new DocumentIssueContext(type, dto, connection, dbTransaction), ct);
            }
        }

        await HandleAsync(document, type, dto, transition, reason, connection, dbTransaction, ct);
        if (transition.Effect == DocumentEffect.Issue && document.CounterOfAppId is { } original)
        {
            await CancelWhenCounteredAsync(original, document, connection, dbTransaction, ct);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (transition.Effect == DocumentEffect.Issue)
        {
            await audit.WriteAsync("issued", new RecordRef(DocumentRecord.Type, document.AppId), T("doc.Audit.Issued", T(type.NameKey), document.Number ?? string.Empty), ct);
        }

        return ToDto(document, type, []);
    }

    /// <summary>
    /// The transitions open to <paramref name="document"/>. An issued counter document is final, whatever the flow of its type says: what it gave
    /// back may be ordered, delivered or billed again by then, so a mistake is repaired with a new document.
    /// </summary>
    private static IEnumerable<DocumentTransition> Allowed(DocumentTypeDefinition type, Document document) =>
        type.Flow.Allowed(document.State).Where(t => t.Effect != DocumentEffect.Cancel || document.Kind == DocumentKind.Regular || document.Phase != DocumentPhase.Issued);

    /// <summary>
    /// The one lock rule of a chain: whoever makes a document from others, changes a draft, deletes it or changes the state of a document holds the
    /// rows of <paramref name="appIds"/> and of every document they go back to, originals of counter documents too, until the transaction ends;
    /// taken here in one go in the order of their database id, and read only then. Whoever touches the same pieces goes back to the same document, so
    /// one that takes, takes back or issues sees all or nothing of what another one does to pieces and money, an order is not cancelled while its
    /// bill is issued, a double click is refused by the revision before it takes a number, and no two wait for each other.
    /// </summary>
    /// <remarks>
    /// The statement finds the documents before their rows are locked. That is safe: a link is written with the document it leads to, from issued
    /// ones, and goes only with a draft, which nothing is made from. What a document goes back to is the same from its first moment on.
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

    private async Task IssueAsync(Document document, DocumentTypeDefinition type, CancellationToken ct)
    {
        if (document.IsFixed)
        {
            throw Issued();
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
            var range = (types.Find(document.TypeId)?.Definition ?? type).NumberRange;
            document.NumberRange = range;
            document.Number = await numbers.NextAsync(db, range, document.DocumentDate, ct);
        }

        document.Phase = DocumentPhase.Issued;
        document.IssuedAt = host.Clock.GetUtcNow().UtcDateTime;
        document.IssuedBy = Actor.PersonId;
    }

    /// <summary>Tells the handler of the type, in the transaction; its events go to the outbox with the change.</summary>
    private async Task HandleAsync(
        Document document,
        DocumentTypeDefinition type,
        DocumentDto dto,
        DocumentTransition transition,
        string? reason,
        System.Data.Common.DbConnection connection,
        System.Data.Common.DbTransaction transaction,
        CancellationToken ct)
    {
        if (types.Find(type.Id)?.Handler is not { } handlerType)
        {
            return;
        }

        var sources = await db.Set<DocumentLink>().AsNoTracking()
            .Where(l => l.ToDocumentId == document.Id && l.Kind == DocumentLinkKind.Successor)
            .Join(db.Set<Document>(), l => l.FromDocumentId, d => d.Id, (l, d) => d.AppId)
            .ToListAsync(ct);
        var handler = RecordParts.Make<IDocumentTypeHandler>(services, handlerType);
        await handler.OnTransitionAsync(new DocumentTransitionContext(type, dto, transition, reason, sources, connection, transaction, db.Publish), ct);
    }

    /// <summary>
    /// After a counter document was issued: when the counter documents now take back every quantity of the original, the original is
    /// cancelled (phase <see cref="DocumentPhase.Cancelled"/>, the cancelled state of its type) and its handler hears it. The transition
    /// holds the row of the original, so two that take back the rest at the same moment count each other.
    /// </summary>
    private async Task CancelWhenCounteredAsync(Guid originalId, Document counter, System.Data.Common.DbConnection connection, System.Data.Common.DbTransaction transaction, CancellationToken ct)
    {
        var original = await LoadAsync(originalId, tracking: true, ct);
        if (original is null || original.Phase != DocumentPhase.Issued)
        {
            return;
        }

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
        if (!items.All(l => takenBack.GetValueOrDefault(l.AppId) == l.Quantity))
        {
            return;
        }

        var type = types.Find(original.TypeId)?.Definition ?? throw NotFound();
        var from = original.State;
        original.Phase = DocumentPhase.Cancelled;
        original.State = type.CancelledState ?? original.State;
        original.StateChangedAt = host.Clock.GetUtcNow().UtcDateTime;
        var transition = new DocumentTransition(DocumentTransitionContext.CounterAction, from, original.State, DocumentEffect.Cancel);
        await HandleAsync(original, type, ToDto(original, type, []), transition, null, connection, transaction, ct);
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
