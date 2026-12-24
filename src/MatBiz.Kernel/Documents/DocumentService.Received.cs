using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// The papers of others (W-04, <see cref="DocumentTypeDefinition.IsReceived"/>): the amounts are what the partner wrote, the number is its own, and which
/// orders and deliveries a paper is for may be found out later.
/// </summary>
internal sealed partial class DocumentService
{
    public async Task<DocumentDto> LinkSourcesAsync(Guid appId, IReadOnlyCollection<Guid> sources, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await LockAsync([appId, .. sources], ct);
            var document = await LoadAsync(appId, tracking: true, ct) ?? throw NotFound();
            var type = Write(document.TypeId);
            db.ExpectRevision(document, revision);
            RequireDraft(document);
            if (await NameSourcesAsync(document, type, sources, checkRights: true, ct))
            {
                db.Entry(document).Property(nameof(BizEntity.UpdateDate)).IsModified = true;
                await db.SaveChangesAsync(ct);
            }

            var problems = await ComputeAsync(document, type, Contracts.Extensions.LineStage.Draft, [], ct);
            db.ChangeTracker.Clear();
            await transaction.CommitAsync(ct);
            return ToDto(document, type, problems);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    public async Task<DocumentDto> FollowDraftAsync(Guid appId, long? revision, Func<DocumentDraftContext, CancellationToken, Task> follow, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(follow);
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await LockAsync([appId], ct);
            var document = await LoadAsync(appId, tracking: true, ct) ?? throw NotFound();
            var type = Write(document.TypeId);
            db.ExpectRevision(document, revision);
            RequireDraft(document);
            var context = DraftContext(document, type, isNew: false, transaction.GetDbTransaction());
            await follow(context, ct);
            if (context.Touched)
            {
                db.Entry(document).Property(nameof(BizEntity.UpdateDate)).IsModified = true;
            }

            await db.SaveChangesAsync(ct);
            var problems = await ComputeAsync(document, type, Contracts.Extensions.LineStage.Draft, [], ct);
            db.ChangeTracker.Clear();
            await transaction.CommitAsync(ct);
            return ToDto(document, type, problems);
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// Tells the handler of the type that a draft was saved, in the transaction of the save (<see cref="IDocumentTypeHandler.OnSavedAsync"/>); what it adds to
    /// the outbox and to the chain is saved here.
    /// </summary>
    private async Task SavedAsync(Document document, DocumentTypeDefinition type, bool isNew, System.Data.Common.DbTransaction transaction, CancellationToken ct)
    {
        if (types.Find(type.Id)?.Handler is not { } handler)
        {
            return;
        }

        var context = DraftContext(document, type, isNew, transaction);
        await RecordParts.Make<IDocumentTypeHandler>(services, handler).OnSavedAsync(context, ct);
        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(ct);
        }
    }

    private DocumentDraftContext DraftContext(Document document, DocumentTypeDefinition type, bool isNew, System.Data.Common.DbTransaction transaction) =>
        new(type, ToDto(document, type, []), isNew, db.Database.GetDbConnection(), transaction, db.Publish, (sources, token) => NameSourcesAsync(document, type, sources, checkRights: false, token));

    /// <summary>Puts the links of a received paper to <paramref name="sources"/> and what its lines were taken from; true when they changed. Nothing is saved.</summary>
    private async Task<bool> NameSourcesAsync(Document document, DocumentTypeDefinition type, IReadOnlyCollection<Guid> sources, bool checkRights, CancellationToken ct)
    {
        if (!type.IsReceived || document.Kind != DocumentKind.Regular)
        {
            throw new BizException("predecessor_not_allowed", "doc.Error.PredecessorNotAllowed") { Field = nameof(SuccessorInput.Sources) };
        }

        var wanted = await db.Set<Document>().AsNoTracking()
            .Where(d => sources.Contains(d.AppId))
            .Select(d => new { d.Id, d.AppId, d.TypeId, d.Kind, d.IssuedAt })
            .ToListAsync(ct);
        if (wanted.Count != sources.Distinct().Count())
        {
            throw NotFound();
        }

        foreach (var source in wanted)
        {
            if (checkRights)
            {
                Read(source.TypeId);
            }

            if (!type.Predecessors.Contains(source.TypeId, StringComparer.Ordinal))
            {
                throw new BizException("predecessor_not_allowed", "doc.Error.PredecessorNotAllowed") { Field = nameof(SuccessorInput.Sources) };
            }

            if (source.IssuedAt is null || source.Kind != DocumentKind.Regular)
            {
                throw new BizException("source_not_issued", "doc.Error.SourceNotIssued") { Field = nameof(SuccessorInput.Sources) };
            }
        }

        // what its lines were taken from stays named, whatever else it is for
        var taken = document.Lines.Select(l => l.SourceLineAppId).OfType<Guid>().ToList();
        var origins = await db.Set<DocumentLine>().AsNoTracking().Where(l => taken.Contains(l.AppId)).Select(l => l.DocumentId).Distinct().ToListAsync(ct);
        var ids = wanted.Select(w => w.Id).Concat(origins).ToHashSet();
        var links = await db.Set<DocumentLink>().Where(l => l.ToDocumentId == document.Id && l.Kind == DocumentLinkKind.Successor).ToListAsync(ct);
        var gone = links.Where(l => !ids.Contains(l.FromDocumentId)).ToList();
        var added = ids.Where(id => links.All(l => l.FromDocumentId != id)).Order().ToList();
        db.RemoveRange(gone);
        db.AddRange(added.Select(id => new DocumentLink { FromDocumentId = id, ToDocumentId = document.Id, Kind = DocumentLinkKind.Successor }));
        return gone.Count + added.Count > 0;
    }

    /// <summary>
    /// The totals of a paper of a partner: its own amounts where it stated them (<see cref="StatedTotals.Apply"/>), what does not fit named as a problem. The
    /// counter document that takes back the last of it has exactly what is left of those amounts, so nothing of a rounding stays behind.
    /// </summary>
    private async Task<DocumentTotals> StatedAsync(Document document, DocumentTotals computed, List<DocumentProblemDto> problems, CancellationToken ct)
    {
        if (document.Kind != DocumentKind.Regular)
        {
            document.Stated = null;
            if (document.CounterOfAppId is not { } id || await LoadAsync(id, tracking: false, ct) is not { } original || !await TakesBackTheRestAsync(original, document, ct))
            {
                return computed with { Rounding = 0m };
            }

            var before = await db.Set<Document>().AsNoTracking()
                .Where(d => d.CounterOfAppId == id && d.AppId != document.AppId && d.Phase == DocumentPhase.Issued)
                .Select(d => new { d.TaxLines, d.Stated })
                .ToListAsync(ct);
            var others = before.Select(d => Read<StatedTotals>(d.Stated)).OfType<StatedTotals>().ToList();
            var whole = Read<StatedTotals>(original.Stated);
            var rest = new StatedTotals([], null, -(whole?.Rounding ?? 0m) - others.Sum(o => o.Rounding), -(whole?.Prepaid ?? 0m) - others.Sum(o => o.Prepaid));
            document.Stated = rest.Rounding != 0m || rest.Prepaid != 0m ? Json(rest) : null;
            var lines = StatedTotals.Rest(Read<List<TaxLine>>(original.TaxLines) ?? [], before.SelectMany(d => Read<List<TaxLine>>(d.TaxLines) ?? []));
            return StatedTotals.Of(computed, lines) with { Rounding = rest.Rounding, Prepaid = rest.Prepaid };
        }

        if (Read<StatedTotals>(document.Stated) is not { } stated)
        {
            return computed with { Rounding = 0m };
        }

        var result = StatedTotals.Apply(computed, stated);
        switch (result.Fit)
        {
            case StatedFit.Rounded:
                Notice(problems, Codes.StatedRounded, nameof(DocumentInput.Stated), Money(result.Totals.Gross, document), Money(computed.Gross, document));
                break;
            case StatedFit.Differs:
                Notice(problems, Codes.StatedDiffers, nameof(DocumentInput.Stated), Money(result.Totals.Gross, document), Money(computed.Gross, document));
                break;
            case StatedFit.Unusable:
                Add(problems, Codes.StatedUnusable, nameof(DocumentInput.Stated), null, Money(stated.StatedGross ?? 0m, document), Money(computed.Gross, document));
                break;
        }

        return result.Totals;
    }

    /// <summary>The amounts of an input as they are stored: to the cent, one entry per case and rate; null when it says nothing.</summary>
    private static StatedTotals? StatedOf(DocumentStatedDto? input)
    {
        if (input is null)
        {
            return null;
        }

        static decimal Cents(decimal amount)
        {
            Check(Math.Abs(amount) <= MaxAmount, nameof(DocumentInput.Stated), "doc.Error.AmountTooLarge");
            return Rounding.Commercial(amount, 2);
        }

        Check(input.Taxes is null || input.Taxes.Count <= 50, nameof(DocumentInput.Stated), "doc.Error.AmountTooLarge");
        var taxes = (input.Taxes ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t.TaxCase) && t.Percent is >= 0m and <= 100m)
            .GroupBy(t => (Case: t.TaxCase.Trim(), Percent: Rounding.Commercial(t.Percent, 2)))
            .Select(g => new StatedTax(g.Key.Case, g.Key.Percent, Cents(g.Sum(t => t.Net)), Cents(g.Sum(t => t.Tax))))
            .ToList();
        var stated = new StatedTotals(taxes, taxes.Count > 0 || input.Gross is not { } gross ? null : Cents(gross), Cents(input.Rounding), Cents(input.Prepaid));
        return stated.StatedGross is null && stated.Rounding == 0m && stated.Prepaid == 0m ? null : stated;
    }

    private static DocumentStatedDto? StatedDto(StatedTotals? stated) => stated is null ? null : new DocumentStatedDto
    {
        Taxes = [.. stated.Taxes.Select(t => new DocumentStatedTaxDto(t.TaxCase, t.Percent, t.Net, t.Tax))],
        Gross = stated.StatedGross,
        Rounding = stated.Rounding,
        Prepaid = stated.Prepaid,
    };

    /// <summary>The amount of the partner for a line; dropped when what it was the amount of changed under it.</summary>
    private static decimal? StatedAmountOf(DocumentLine line, DocumentLineInput input, DocumentTypeDefinition type, bool keep)
    {
        if (!type.IsReceived || input.Kind == DocumentLineKind.Text || input.StatedAmount is not { } amount)
        {
            return null;
        }

        Check(Math.Abs(amount) <= MaxAmount, "Lines.StatedAmount", "doc.Error.TooLarge");
        amount = Rounding.Commercial(amount, 2);
        var same = line.Quantity == Rounding.Commercial(input.Quantity, 3)
            && line.UnitPrice == Rounding.Commercial(input.UnitPrice, 4)
            && line.DiscountPercent == Rounding.Commercial(input.DiscountPercent, 2);
        return keep || same || line.StatedAmount != amount ? amount : null;
    }

    /// <summary>The part of the partner's amount of <paramref name="line"/> that belongs to <paramref name="quantity"/> of it.</summary>
    private static decimal? StatedShare(DocumentLine line, decimal quantity) =>
        line.StatedAmount is not { } amount ? null
        : line.Quantity == 0m ? 0m
        : Rounding.Commercial(amount * quantity / line.Quantity, 2);

    /// <summary>The fields of an input with what the document was made with (<see cref="DocumentFieldDefinition.Fixed"/>).</summary>
    private static IReadOnlyDictionary<string, JsonElement>? WithFixed(Document document, IReadOnlyDictionary<string, JsonElement>? values, DocumentTypeDefinition type)
    {
        if (document.Id == 0 || !type.Fields.Any(f => f.Fixed))
        {
            return values;
        }

        var stored = Read<Dictionary<string, JsonElement>>(document.Fields) ?? [];
        var kept = (values ?? new Dictionary<string, JsonElement>()).Where(v => !type.Fields.Any(f => f.Fixed && f.Key == v.Key)).ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
        foreach (var field in type.Fields.Where(f => f.Fixed && stored.ContainsKey(f.Key)))
        {
            kept[field.Key] = stored[field.Key];
        }

        return kept;
    }

    private static string? PartnerNumberOf(Document document, DocumentTypeDefinition type) =>
        type.PartnerNumberField is { } key
        && Read<Dictionary<string, JsonElement>>(document.Fields) is { } fields
        && fields.TryGetValue(key, out var value)
        && value.ValueKind == JsonValueKind.String
            ? Cut(Clean(value.GetString()), Document.TextLength)
            : null;

    /// <summary>An amount for a text to the one who acts, with the currency.</summary>
    private string Money(decimal amount, Document document) =>
        amount.ToString("N2", CultureInfo.GetCultureInfo(Actor.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en-GB" : "de-DE")) + " " + document.Currency;
}
