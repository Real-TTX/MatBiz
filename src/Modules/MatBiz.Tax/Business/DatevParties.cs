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

        // nor one documents were booked on, of a collective account the company had before
        foreach (var account in await scope.Db.DatevExportItem.AsNoTracking().Where(i => i.Account != null).Select(i => i.Account).Distinct().ToListAsync(ct))
        {
            // as long as the accounts are now: that is how what belongs to these documents is booked on
            if (DatevAccountPlan.Fit(account!, book.Setting.AccountLength + 1) is { } fitted)
            {
                _used.Add(int.Parse(fitted, NumberStyles.None, CultureInfo.InvariantCulture));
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
            account = Free(Math.Max(from, _known.Where(k => k.Key.Role == role).Select(k => k.Value + 1).DefaultIfEmpty(0).Max()));
            if (account > last)
            {
                // at the end of the range: what is free from the first number on, which may have been lowered since
                account = Free(from);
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

    /// <summary>The account a contact has now, without giving it one; null for none.</summary>
    public string? Now(Guid? contact, DatevRole role) =>
        !Individual || contact is not { } id ? book.Plan.Plain(role == DatevRole.Debtor ? DatevPurpose.DebtorCollective : DatevPurpose.CreditorCollective)
        : _known.TryGetValue((id, role), out var account) ? account.ToString(CultureInfo.InvariantCulture) : null;

    /// <summary>The first number nobody has from <paramref name="account"/> on.</summary>
    private int Free(int account)
    {
        while (_used.Contains(account))
        {
            account++;
        }

        return account;
    }

    /// <summary>
    /// The master data for the file: of everybody with a number of its own and a document in this export, as the newest of these documents names it, and the name alone of a new one that only paid.
    /// Left out is whoever would take the address away the tax adviser has: a known one who only paid, and one of whom an earlier export had a newer document.
    /// </summary>
    public async Task<IReadOnlyList<DatevPartyRow>> RowsAsync(IReadOnlyList<DatevDocument> documents, CancellationToken ct)
    {
        if (!Individual)
        {
            return [];
        }

        var own = _known.Values.Select(a => a.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal);
        var parties = documents.Where(d => own.Contains(d.Party)).GroupBy(d => d.Party, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.OrderBy(d => d.PartyDay).Last(), StringComparer.Ordinal);
        var accounts = parties.Keys.ToList();
        var sent = await scope.Db.DatevExportItem.AsNoTracking().Where(i => i.PartyDay != null && accounts.Contains(i.Account!)).GroupBy(i => i.Account!)
            .Select(g => new { Account = g.Key, Day = g.Max(i => i.PartyDay)!.Value }).ToDictionaryAsync(g => g.Account, g => g.Day, StringComparer.Ordinal, ct);
        var newest = parties.Where(p => !(sent.TryGetValue(p.Key, out var day) && day > p.Value.PartyDay)).ToDictionary(p => p.Value.Id, p => p.Key);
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
