using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// The proposal of the tax case by what a document sells (<see cref="SupplyCases"/>), with what MatBiz knows of it: the kind of the items of its lines
/// and the case fixed at its contact. The one place for the core and for the editor.
/// </summary>
internal sealed class SupplyProposal(ITaxProfiles taxes, IItemReader items, IContactReader contacts)
{
    /// <summary>The cases for goods and for services with <paramref name="partner"/>.</summary>
    public async Task<SupplyCases> CasesAsync(DocumentTypeDefinition type, DocumentPartyDto? partner, CancellationToken ct) =>
        SupplyCases.Of(await taxes.ForCompanyAsync(ct), await taxes.SituationAsync(type.Direction, partner, ct: ct));

    /// <summary>
    /// Whether the case of a document of <paramref name="type"/> is proposed by what it sells: not where the type has its own (a voucher), nobody sees a
    /// case (a delivery note), or the paper of a supplier states its taxes (<paramref name="stated"/>).
    /// </summary>
    public async Task<bool> AppliesAsync(DocumentTypeDefinition type, bool stated, CancellationToken ct) =>
        type.ShowPrices && !stated && (await taxes.ForCompanyAsync(ct)).Case(type.DefaultTaxCase) is null;

    /// <summary>What each of <paramref name="lines"/> (its item and its own case) sells; the items are only read when goods and services differ.</summary>
    public async Task<IReadOnlyList<SupplyLine>> SoldAsync(IReadOnlyList<(Guid? Item, string? OwnCase)> lines, bool differ, CancellationToken ct)
    {
        var ids = differ ? lines.Select(l => l.Item).OfType<Guid>().Distinct().ToList() : [];
        var kinds = ids.Count == 0 ? [] : (await items.FindManyAsync(ids, ct)).ToDictionary(i => i.AppId, i => KindOf(i.Kind));
        return [.. lines.Select(l => new SupplyLine(l.Item is { } id && kinds.TryGetValue(id, out var kind) ? kind : null, string.IsNullOrWhiteSpace(l.OwnCase) ? null : l.OwnCase.Trim()))];
    }

    /// <summary>Whether <paramref name="taxCase"/> is the one fixed at the contact: it holds for whatever is sold.</summary>
    public async Task<bool> IsContactsAsync(Guid? contact, string? taxCase, CancellationToken ct) =>
        contact is { } id && !string.IsNullOrWhiteSpace(taxCase) && contacts.Available && (await contacts.SnapshotAsync(id, null, ct))?.TaxCase == taxCase.Trim();

    /// <summary>
    /// The case of the document and the own cases of the lines of <paramref name="input"/> for its partner, who was <paramref name="before"/> until now
    /// (null: none). <paramref name="fixedCase"/> is the one of the contact, else what the lines sell decides.
    /// </summary>
    public async Task<DocumentInput> ProposeAsync(DocumentTypeDefinition type, DocumentPartyDto? before, DocumentInput input, string? fixedCase, CancellationToken ct)
    {
        var (old, now) = (await CasesAsync(type, before, ct), await CasesAsync(type, input.Contact, ct));
        var lines = old.Cleared(await SoldAsync(Of(input), old.Differ || now.Differ, ct));
        var head = fixedCase ?? now.ForDocument(lines);
        return With(input with { TaxCase = head }, fixedCase is null ? now.Spread(head, lines) : lines);
    }

    /// <summary>
    /// <paramref name="input"/> with the own cases its lines need for another partner than <paramref name="before"/>; the case of the document is the one
    /// it says. As it is when both partners are taxed alike.
    /// </summary>
    public async Task<DocumentInput> FollowAsync(DocumentTypeDefinition type, DocumentPartyDto? before, DocumentInput input, CancellationToken ct)
    {
        var (old, now) = (await CasesAsync(type, before, ct), await CasesAsync(type, input.Contact, ct));
        if (old == now || !await AppliesAsync(type, IsStated(type, input), ct))
        {
            return input;
        }

        var lines = old.Cleared(await SoldAsync(Of(input), old.Differ || now.Differ, ct));
        return With(input, await IsContactsAsync(input.ContactId, input.TaxCase, ct) ? lines : now.Spread(input.TaxCase?.Trim(), lines));
    }

    /// <summary>
    /// The lines of <paramref name="after"/> for its partner, who was that of <paramref name="before"/> until now, line by line (<see cref="SupplyCases.Moved"/>):
    /// for a template whose own case is not worked out from its lines. The case fixed at the contact holds for all of them.
    /// </summary>
    public async Task<DocumentInput> MoveAsync(DocumentTypeDefinition type, DocumentInput before, DocumentInput after, CancellationToken ct)
    {
        var (old, now) = (await CasesAsync(type, before.Contact, ct), await CasesAsync(type, after.Contact, ct));
        if (!await AppliesAsync(type, IsStated(type, after), ct))
        {
            return after;
        }

        var lines = await SoldAsync(Of(after), old.Differ || now.Differ, ct);
        return With(after, await IsContactsAsync(after.ContactId, after.TaxCase, ct)
            ? old.Cleared(lines)
            : [.. lines.Select(l => l with { OwnCase = old.Moved(now, l, before.TaxCase?.Trim(), after.TaxCase?.Trim()) })]);
    }

    /// <summary>
    /// <paramref name="input"/> as it is stored: without a case it gets the one for what it sells; when every line has the other one, that is the case of
    /// the document (<see cref="SupplyCases.Settle"/>).
    /// </summary>
    public async Task<DocumentInput> SettleAsync(DocumentTypeDefinition type, DocumentInput input, CancellationToken ct)
    {
        if (!await AppliesAsync(type, IsStated(type, input), ct))
        {
            return input;
        }

        if (string.IsNullOrWhiteSpace(input.TaxCase))
        {
            return await ProposeAsync(type, input.Contact, input, null, ct);
        }

        // only lines with a case of their own can move that of the document
        var cases = await CasesAsync(type, input.Contact, ct);
        var own = Of(input);
        if (!cases.Differ || own.Count == 0 || own.Any(l => string.IsNullOrWhiteSpace(l.OwnCase)))
        {
            return input;
        }

        // the case fixed at the contact holds for whatever is sold: a line that says another one moves only itself
        if (await IsContactsAsync(input.ContactId, input.TaxCase, ct))
        {
            return input;
        }

        var (head, lines) = cases.Settle(input.TaxCase.Trim(), await SoldAsync(own, true, ct));
        return With(input with { TaxCase = head }, lines);
    }

    /// <summary>Whether the paper of a supplier states its taxes: they are read from it, never proposed.</summary>
    public static bool IsStated(DocumentTypeDefinition type, DocumentInput input) => type.IsReceived && input.Stated?.Taxes is { Count: > 0 };

    /// <summary>The lines that sell something: the item and the own case of each.</summary>
    public static IReadOnlyList<(Guid? Item, string? OwnCase)> Of(DocumentInput input) =>
        [.. (input.Lines ?? []).Where(l => l.Kind == DocumentLineKind.Item).Select(l => (l.ItemId, l.TaxCase))];

    private static DocumentInput With(DocumentInput input, IReadOnlyList<SupplyLine> sold)
    {
        var next = 0;
        return input with { Lines = [.. (input.Lines ?? []).Select(l => l.Kind == DocumentLineKind.Item ? l with { TaxCase = sold[next++].OwnCase } : l)] };
    }

    private static SupplyKind KindOf(ItemKind kind) => kind == ItemKind.Service ? SupplyKind.Service : SupplyKind.Goods;
}
