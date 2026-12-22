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
        await LockAsync(appId, ct);
        var document = await LoadAsync(appId, tracking: true, ct) ?? throw NotFound();
        var type = Read(document.TypeId);
        db.ExpectRevision(document, revision);
        var transition = type.Flow.Find(document.State, action)
            ?? throw new BizException("action_not_allowed", "doc.Error.ActionNotAllowed", action) { Field = "action" };
        Actor.Demand(type.PermissionOf(transition));
        reason = Clean(reason);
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
    /// Locks the row of a document until the transaction ends. A transition asked for twice at once (a double click) waits here, then reads what
    /// the first one made of the document and is refused by its revision, before it takes a number or draws the PDF.
    /// </summary>
    private async Task LockAsync(Guid appId, CancellationToken ct)
    {
#pragma warning disable EF1003 // the schema is no input
        await db.Database.ExecuteSqlRawAsync(
            "SELECT 1 FROM \"" + db.DatabaseSchema + "\".\"Document\" WHERE \"AppId\" = {0} AND \"CompanyId\" = {1} FOR UPDATE",
            [appId, RequireCompany()],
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
    /// cancelled (phase <see cref="DocumentPhase.Cancelled"/>, the cancelled state of its type) and its handler hears it.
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
        if (!items.All(l => takenBack.GetValueOrDefault(l.AppId) >= l.Quantity))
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
