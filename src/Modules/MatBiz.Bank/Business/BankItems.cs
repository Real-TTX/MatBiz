using MatBiz.Contracts;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Banking;
using MatBiz.Domain.Companies;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Bank.Business;

/// <summary>An open item of another module as the bank sees it; every amount without a sign.</summary>
internal sealed record BankItem
{
    /// <summary>The name of the item: what an assignment and the matcher use.</summary>
    public required Guid ItemId { get; init; }

    public required BankItemKind Kind { get; init; }

    public required Guid DocumentId { get; init; }

    public string? Number { get; init; }

    public string? ExternalNumber { get; init; }

    public Guid? ContactId { get; init; }

    public string? Partner { get; init; }

    public string? Iban { get; init; }

    public DateOnly Date { get; init; }

    public DateOnly? Due { get; init; }

    public required string Currency { get; init; }

    public decimal Amount { get; init; }

    public decimal Open { get; init; }

    /// <summary>The item says a cash discount: how much it is on a day is asked when it counts.</summary>
    public bool HasDiscount { get; init; }

    /// <summary>The supplier invoice, which knows its discount itself; null for own invoices.</summary>
    public PayableDto? Payable { get; init; }
}

/// <summary>Whose account an account is.</summary>
/// <param name="Known">The accounts of each contact.</param>
/// <param name="Shared">Accounts that say nothing about who paid.</param>
internal sealed record PartnerAccounts(IReadOnlyDictionary<Guid, HashSet<string>> Known, IReadOnlySet<string> Shared);

/// <summary>What movements can pay, from the contracts of <c>payments</c> and <c>purchasing</c>: only what the one who acts may see.</summary>
internal sealed class BankItems(BankScope scope)
{
    /// <summary>
    /// The open items for money that came in (<paramref name="incoming"/>) or went out: invoices to customers and credit notes suppliers pay back, or supplier invoices.
    /// </summary>
    public async Task<List<BankItem>> OpenAsync(bool incoming, CancellationToken ct)
    {
        var items = new List<BankItem>();
        if (incoming && scope.Sees(BankItemKind.Invoice))
        {
            items.AddRange((await scope.Service<IReceivablesReader>().OpenAsync(ct: ct)).Where(i => i.Open > 0m).Select(i => new BankItem
            {
                ItemId = i.Id, Kind = BankItemKind.Invoice, DocumentId = i.DocumentAppId, Number = i.DocumentNumber, ContactId = i.ContactAppId, Partner = i.ContactName,
                Date = i.DocumentDate, Due = i.DueDate, Currency = i.Currency, Amount = Math.Max(i.Amount, i.Open), Open = i.Open, HasDiscount = i.DiscountPercent > 0m && i.DiscountUntil is not null,
            }));
        }

        if (scope.Sees(BankItemKind.Incoming))
        {
            items.AddRange((await scope.Service<IPayablesReader>().OpenAsync(ct: ct)).Where(p => incoming ? p.Open < 0m : p.Open > 0m).Select(p => new BankItem
            {
                ItemId = p.InvoiceId, Kind = BankItemKind.Incoming, DocumentId = p.InvoiceId, Number = p.Number, ExternalNumber = p.ExternalNumber, ContactId = p.SupplierId, Partner = p.SupplierName,
                Iban = Iban.Normalize(p.Iban), Date = p.InvoiceDate, Due = p.DueDate, Currency = p.Currency, Amount = Math.Max(Math.Abs(p.Payable), Math.Abs(p.Open)), Open = Math.Abs(p.Open),
                HasDiscount = p.CashDiscountPercent > 0m || p.CashDiscount != 0m, Payable = p,
            }));
        }

        return items;
    }

    /// <summary>The items as the matcher takes them, with the accounts that are known to be those of their partners.</summary>
    public static OpenItemSet Matchable(IEnumerable<BankItem> items, PartnerAccounts partners) => new(items.Select(i => new OpenItem(
        i.ItemId, i.Kind.ToString(), i.ExternalNumber ?? i.Number, i.Amount, i.Partner, i.Date, partners.Shared.Contains(i.Iban ?? string.Empty) ? null : i.Iban, i.Amount - i.Open)
    {
        PartyIbans = i.ContactId is { } contact && partners.Known.TryGetValue(contact, out var known) ? known : [],
    }));

    /// <summary>
    /// Who pays from which account: the accounts the contacts have and, with <paramref name="learned"/>, what earlier movements were assigned to. An account that leads to more
    /// than one of them says nothing about who paid (PayPal, Klarna, a factoring bank) and counts for nobody, nor does an account of the company itself. What was learned from
    /// one movement may be such an account too, so it only suggests and never books. At most a few hundred contacts are looked up, the rest is matched by number, amount and name.
    /// </summary>
    public async Task<PartnerAccounts> PartnersAsync(IReadOnlyCollection<BankItem> items, IEnumerable<string?> accounts, bool learned, CancellationToken ct)
    {
        var ibans = accounts.Select(Iban.Normalize).Where(Iban.IsValid).Distinct(StringComparer.Ordinal).ToList();
        if (ibans.Count == 0)
        {
            return new PartnerAccounts(new Dictionary<Guid, HashSet<string>>(), new HashSet<string>());
        }

        // whom an account leads to, and whether that is enough to count
        var leads = new HashSet<(string Iban, Guid Contact)>();
        var counts = new HashSet<(string Iban, Guid Contact)>();
        leads.UnionWith(items.Where(i => i.ContactId is not null && !string.IsNullOrEmpty(i.Iban)).Select(i => (i.Iban!, i.ContactId!.Value)));

        var before = await scope.Db.BankAllocation.AsNoTracking()
            .Where(a => a.ContactId != null && a.PaymentId != null && !a.TakenBack && a.BankTransaction.CounterpartyIban != null && ibans.Contains(a.BankTransaction.CounterpartyIban))
            .Select(a => new { a.ContactId, a.BankTransaction.CounterpartyIban }).Distinct().ToListAsync(ct);
        foreach (var known in before)
        {
            leads.Add((known.CounterpartyIban!, known.ContactId!.Value));
            if (learned)
            {
                counts.Add((known.CounterpartyIban!, known.ContactId.Value));
            }
        }

        var contacts = scope.Service<IContactReader>();
        if (contacts.Available)
        {
            foreach (var iban in ibans.Take(500))
            {
                foreach (var match in await contacts.MatchAsync(null, iban, null, ct))
                {
                    leads.Add((iban, match.Contact.AppId));
                    counts.Add((iban, match.Contact.AppId));
                }
            }
        }

        var shared = leads.GroupBy(l => l.Iban).Where(g => g.Count() > 1).Select(g => g.Key)
            .Concat(await scope.Db.BankAccount.AsNoTracking().Where(a => a.Iban != null).Select(a => a.Iban!).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        return new PartnerAccounts(counts.Where(c => !shared.Contains(c.Iban)).GroupBy(c => c.Contact).ToDictionary(g => g.Key, g => g.Select(c => c.Iban).ToHashSet(StringComparer.Ordinal)), shared);
    }

    /// <summary>What a payment of <paramref name="day"/> may take off <paramref name="item"/>: the most, and what its paper says.</summary>
    public async Task<SettlementTarget> TargetAsync(BankItem item, DateOnly day, CancellationToken ct)
    {
        if (!item.HasDiscount)
        {
            return new SettlementTarget(item.Open);
        }

        if (item.Payable is { } payable)
        {
            // what comes back of an invoice paid with cash discount is less by it, whenever it comes
            var known = Math.Abs(payable.CashDiscount);
            if (payable.Open < 0m)
            {
                return new SettlementTarget(item.Open, Math.Min(known, item.Open));
            }

            if (!CashDiscountRules.IsWithin(day, payable.CashDiscountUntil))
            {
                return new SettlementTarget(item.Open);
            }

            var printed = CashDiscountRules.Printed(item.Open, payable.CashDiscountPercent, TaxProfiles.CashRoundingOf(item.Currency));
            return new SettlementTarget(item.Open, Math.Max(CashDiscountRules.On(item.Open, payable.CashDiscountPercent), printed), printed);
        }

        if (!scope.Actor.Has(BankScope.ReadPayments))
        {
            return new SettlementTarget(item.Open);
        }

        // the module payments knows its grace days and roundings: it is asked for all of the item, and what it wants less is the discount
        try
        {
            var proposal = await scope.Service<IPaymentBooking>().ProposeAsync(new PaymentProposalQuery(null, null, day, [item.ItemId]), ct);
            return proposal.Items is [{ } one] ? new SettlementTarget(one.Item.Open, one.DiscountAllowed, one.Discount) : new SettlementTarget(item.Open);
        }
        catch (BizException)
        {
            // paid in the meantime: the booking will say so
            return new SettlementTarget(item.Open);
        }
    }

    /// <summary>The item for people and programs, with what the matcher said about it.</summary>
    public BankMatchDto ToDto(BankItem item, string currency, MatchCandidate? match, SettlementTarget? target = null, SettlementShare? share = null)
    {
        var language = scope.Actor.Language;
        var number = item.ExternalNumber ?? item.Number ?? string.Empty;
        return new BankMatchDto
        {
            ItemId = item.ItemId,
            Kind = item.Kind,
            DocumentId = item.DocumentId,
            DocumentNumber = item.Number,
            ExternalNumber = item.ExternalNumber,
            PartnerName = scope.Actor.Has(BankScope.ReadContacts) ? item.Partner : null,
            DocumentDate = item.Date,
            DueDate = item.Due,
            Currency = item.Currency,
            Open = item.Open,
            DiscountAllowed = target?.Discount ?? 0m,
            Score = match?.Score ?? 0,
            Reasons = match is null ? [] : [.. match.Reasons.Select(r => new BankMatchReasonDto(BankText.Code(r), Text.In(language, r, r == MatchReason.Number ? [number] : [])))],
            AmountFits = match?.AmountFits ?? false,
            CanAssign = item.Currency == currency,
            SuggestedAmount = share?.Amount ?? 0m,
            SuggestedDiscount = share?.Discount ?? 0m,
        };
    }
}
