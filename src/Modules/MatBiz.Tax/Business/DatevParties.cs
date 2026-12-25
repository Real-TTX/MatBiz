using System.Globalization;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Documents;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tax.Business;

/// <summary>
/// Which account a customer or supplier has in one export: the collective one, or its own. Its own is the next free number of the range; it is given with the first export (<paramref name="keep"/>) and
/// never changes, a preview only counts on. A document without a contact always goes to the collective account.
/// </summary>
internal sealed class PartyBook(TaxScope scope, DatevBook book, bool keep)
{
    private readonly Dictionary<(Guid Contact, DatevRole Role), int> _known = [];
    private readonly Dictionary<int, string?> _new = [];
    private readonly HashSet<int> _used = [];

    /// <summary>Whether a range had no number left.</summary>
    public bool IsFull { get; private set; }

    private bool Individual => book.Setting.PartyMode == DatevPartyMode.Individual;

    public async Task LoadAsync(CancellationToken ct)
    {
        if (!Individual)
        {
            return;
        }

        foreach (var party in await scope.Db.DatevParty.AsNoTracking().ToListAsync(ct))
        {
            _known[(party.ContactAppId, party.Role)] = party.Account;
            _used.Add(party.Account);
        }

        // no contact gets the number everybody without one shares
        foreach (var purpose in (DatevPurpose[])[DatevPurpose.DebtorCollective, DatevPurpose.CreditorCollective])
        {
            if (int.TryParse(book.Plan.Plain(purpose), NumberStyles.None, CultureInfo.InvariantCulture, out var shared))
            {
                _used.Add(shared);
            }
        }
    }

    /// <summary>The account of a contact; empty when nobody assigned a collective one.</summary>
    public string Of(Guid? contact, DatevRole role, string? name)
    {
        if (!Individual || contact is not { } id)
        {
            return book.Plan.Plain(role == DatevRole.Debtor ? DatevPurpose.DebtorCollective : DatevPurpose.CreditorCollective) ?? string.Empty;
        }

        if (!_known.TryGetValue((id, role), out var account))
        {
            var from = role == DatevRole.Debtor ? book.Setting.DebtorFrom : book.Setting.CreditorFrom;
            var last = DatevCharts.RangeOf(role, book.Setting.AccountLength).Last;
            account = Math.Max(from, _known.Where(k => k.Key.Role == role).Select(k => k.Value + 1).DefaultIfEmpty(0).Max());
            while (_used.Contains(account))
            {
                account++;
            }

            if (account > last)
            {
                IsFull = true;
                return last.ToString(CultureInfo.InvariantCulture);
            }

            _known[(id, role)] = account;
            _used.Add(account);
            _new[account] = name;
            if (keep)
            {
                scope.Db.Add(new DatevParty { ContactAppId = id, Role = role, Account = account });
            }
        }

        return account.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The master data for the file: of everybody with a number of its own and a document in this export, as the newest of these documents names it, and the name alone of a new one that only paid.
    /// Whoever only paid and is known already is left out, for an empty address would take the one away the tax adviser has.
    /// </summary>
    public async Task<IReadOnlyList<DatevPartyRow>> RowsAsync(IReadOnlyList<DatevDocument> documents, CancellationToken ct)
    {
        if (!Individual)
        {
            return [];
        }

        var own = _known.Values.Select(a => a.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal);
        var newest = documents.Where(d => own.Contains(d.Party)).GroupBy(d => d.Party, StringComparer.Ordinal).ToDictionary(g => g.MaxBy(d => d.Date)!.Id, g => g.Key);
        var rows = new SortedDictionary<int, DatevPartyRow>();
        if (newest.Count > 0)
        {
            var types = new[] { InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote, PurchasingDocuments.Invoice, PurchasingDocuments.CreditNote };
            foreach (var document in await scope.Documents.IssuedAsync(new IssuedDocumentQuery(types, Ids: newest.Keys), ct))
            {
                rows[int.Parse(newest[document.Id], CultureInfo.InvariantCulture)] = RowOf(newest[document.Id], document);
            }
        }

        foreach (var (account, name) in _new.Where(n => !rows.ContainsKey(n.Key)))
        {
            rows[account] = new DatevPartyRow { Account = account.ToString(CultureInfo.InvariantCulture), Name = name };
        }

        return [.. rows.Values];
    }

    private static DatevPartyRow RowOf(string account, DocumentDto document) => new()
    {
        Account = account, IsBusiness = document.Contact?.IsBusiness == true, Name = document.Contact?.Name ?? document.BillingAddress?.Name, VatId = document.Contact?.VatId,
        Street = document.BillingAddress?.Street, PostalCode = document.BillingAddress?.PostalCode, City = document.BillingAddress?.City,
        Country = document.BillingAddress?.Country ?? document.Contact?.Country,
    };
}
