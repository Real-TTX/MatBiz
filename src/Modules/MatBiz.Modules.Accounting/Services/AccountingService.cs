using System.Globalization;
using MatBiz.Modules.Accounting.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Accounting.Services;

/// <summary>One line of an entry to post: the account (by number) and one side.</summary>
public sealed record PostingLine(string Account, decimal Debit, decimal Credit);

public sealed record Posting(DateOnly Date, string Text, IReadOnlyList<PostingLine> Lines, string? ReferenceType = null, long? ReferenceId = null,
    string? ReferenceLabel = null, Guid? EventId = null);

/// <summary>The payload of <c>accounting.entry.posted</c> (version 1).</summary>
public sealed record EntryEventPayload(long Id, long Number, string EntryDate, string Text, decimal Amount, string? ReferenceType, long? ReferenceId);

/// <summary>An account with its sums in a period.</summary>
public sealed record AccountBalance(Account Account, decimal Debit, decimal Credit)
{
    /// <summary>The balance in the account's own direction: assets and expenses debit minus credit, the others credit minus debit.</summary>
    public decimal Balance => Account.Type is AccountType.Asset or AccountType.Expense ? Debit - Credit : Credit - Debit;
}

/// <summary>A line of an account ledger with the running balance.</summary>
public sealed record LedgerLine(JournalEntry Entry, decimal Debit, decimal Credit, decimal Balance);

/// <summary>The VAT of a period: output tax per rate, input tax per rate, and what is payable.</summary>
public sealed record VatReport(IReadOnlyList<(decimal Rate, decimal Base, decimal Tax)> Output, IReadOnlyList<(decimal Rate, decimal Tax)> Input)
{
    public decimal OutputTotal => Output.Sum(o => o.Tax);

    public decimal InputTotal => Input.Sum(i => i.Tax);

    public decimal Payable => OutputTotal - InputTotal;
}

/// <summary>
/// The rules of the books: every entry balances (debit = credit, at least two lines, each line one side), is numbered without gaps per tenant, is
/// never changed (a mistake is reversed), and is not posted into a closed period. The chart of accounts is created on first use.
/// </summary>
public sealed class AccountingService(AccountingDbContext db, ISettings settings, TimeProvider clock)
{
    public const string Receivables = "1400";
    public const string Bank = "1200";

    /// <summary>The first accounts of a trading company (SKR03).</summary>
    public static readonly (string Number, string Name, AccountType Type, decimal? Vat)[] Chart =
    [
        ("0800", "Gezeichnetes Kapital", AccountType.Equity, null),
        ("1000", "Kasse", AccountType.Asset, null),
        ("1200", "Bank", AccountType.Asset, null),
        ("1400", "Forderungen aus Lieferungen und Leistungen", AccountType.Asset, null),
        ("1571", "Abziehbare Vorsteuer 7 %", AccountType.Asset, 7m),
        ("1576", "Abziehbare Vorsteuer 19 %", AccountType.Asset, 19m),
        ("1600", "Verbindlichkeiten aus Lieferungen und Leistungen", AccountType.Liability, null),
        ("1771", "Umsatzsteuer 7 %", AccountType.Liability, 7m),
        ("1776", "Umsatzsteuer 19 %", AccountType.Liability, 19m),
        ("1800", "Privatentnahmen", AccountType.Equity, null),
        ("3400", "Wareneingang 19 % Vorsteuer", AccountType.Expense, 19m),
        ("4100", "Löhne und Gehälter", AccountType.Expense, null),
        ("4210", "Miete", AccountType.Expense, null),
        ("4900", "Sonstige betriebliche Aufwendungen", AccountType.Expense, null),
        ("4930", "Bürobedarf", AccountType.Expense, null),
        ("8100", "Steuerfreie Umsätze", AccountType.Revenue, 0m),
        ("8300", "Erlöse 7 % USt", AccountType.Revenue, 7m),
        ("8400", "Erlöse 19 % USt", AccountType.Revenue, 19m),
    ];

    public DateOnly Today => Fmt.Today(clock);

    /// <summary>The last day of the closed period, or null.</summary>
    public DateOnly? ClosedUntil => DateOnly.TryParseExact(settings.Get(AccountingModule.ModuleId, AccountingModule.Settings.ClosedUntil), "yyyy-MM-dd", out var d) ? d : null;

    public IQueryable<JournalEntry> Entries() => db.JournalEntry.AsNoTracking();

    public Task<JournalEntry?> FindAsync(long id, CancellationToken ct = default)
        => db.JournalEntry.AsNoTracking().Include(e => e.Lines).ThenInclude(l => l.Account).FirstOrDefaultAsync(e => e.Id == id, ct);

    public async Task<List<Account>> AccountsAsync(CancellationToken ct = default)
    {
        await EnsureChartAsync(ct);
        return await db.Account.AsNoTracking().OrderBy(a => a.Number).ToListAsync(ct);
    }

    /// <summary>Creates the chart of accounts of the tenant on first use.</summary>
    public async Task EnsureChartAsync(CancellationToken ct = default)
    {
        if (await db.Account.AnyAsync(ct))
        {
            return;
        }

        foreach (var (number, name, type, vat) in Chart)
        {
            db.Account.Add(new Account { Number = number, Name = name, Type = type, VatRate = vat, IsSystem = true });
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<string?> SaveAccountAsync(long? id, string? number, string? name, AccountType type, decimal? vatRate, CancellationToken ct = default)
    {
        number = number?.Trim() ?? string.Empty;
        name = name?.Trim() ?? string.Empty;
        if (number.Length is < 3 or > 10 || !number.All(char.IsAsciiDigit))
        {
            return "Die Kontonummer hat 3 bis 10 Ziffern.";
        }

        if (name.Length is 0 or > 100)
        {
            return "Bitte gib einen Namen ein (höchstens 100 Zeichen).";
        }

        if (await db.Account.AnyAsync(a => a.Number == number && a.Id != id, ct))
        {
            return "Diese Kontonummer gibt es schon.";
        }

        var account = id is { } existing ? await db.Account.FirstOrDefaultAsync(a => a.Id == existing, ct) : new Account();
        if (account is null)
        {
            return "Das Konto gibt es nicht (mehr).";
        }

        if (account.IsSystem && account.Number != number)
        {
            return "Die Nummer eines Systemkontos bleibt (die automatischen Buchungen brauchen sie).";
        }

        account.Number = number;
        account.Name = name;
        account.Type = type;
        account.VatRate = vatRate;
        if (id is null)
        {
            db.Account.Add(account);
        }

        await db.SaveChangesAsync(ct);
        return null;
    }

    // ------------------------------------------------------------------------------------------------ posting

    /// <summary>Posts an entry (see the class). Returns the entry, or the error; an entry of an event that is already booked returns (null, null).</summary>
    public async Task<(JournalEntry? Entry, string? Error)> PostAsync(Posting posting, long? reverses = null, CancellationToken ct = default)
    {
        await EnsureChartAsync(ct);
        if (posting.EventId is { } eventId && await db.JournalEntry.AnyAsync(e => e.EventId == eventId, ct))
        {
            return (null, null);
        }

        if (ClosedUntil is { } closed && posting.Date <= closed)
        {
            return (null, $"Der Zeitraum bis {Fmt.Date(closed)} ist festgeschrieben.");
        }

        var lines = posting.Lines.Where(l => l.Debit != 0 || l.Credit != 0).ToList();
        if (lines.Count < 2)
        {
            return (null, "Eine Buchung hat mindestens zwei Zeilen.");
        }

        if (lines.Any(l => l.Debit < 0 || l.Credit < 0 || (l.Debit > 0 && l.Credit > 0)))
        {
            return (null, "Jede Zeile hat entweder Soll oder Haben, nie beides und nie negativ.");
        }

        var debit = lines.Sum(l => l.Debit);
        if (debit != lines.Sum(l => l.Credit))
        {
            return (null, $"Soll ({Fmt.Number(debit)}) und Haben ({Fmt.Number(lines.Sum(l => l.Credit))}) sind nicht gleich.");
        }

        if (string.IsNullOrWhiteSpace(posting.Text))
        {
            return (null, "Bitte gib einen Buchungstext ein.");
        }

        var numbers = lines.Select(l => l.Account).Distinct().ToList();
        var accounts = await db.Account.Where(a => numbers.Contains(a.Number)).ToDictionaryAsync(a => a.Number, ct);
        if (numbers.FirstOrDefault(n => !accounts.ContainsKey(n)) is { } unknown)
        {
            return (null, $"Das Konto {unknown} gibt es nicht.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // One posting at a time per tenant: the numbers of the journal have no gaps and no doubles.
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('accounting-journal-' || {0}::text))", [db.CurrentTenantId], ct);
        var number = (await db.JournalEntry.MaxAsync(e => (long?)e.Number, ct) ?? 0) + 1;
        var entry = new JournalEntry
        {
            Number = number,
            EntryDate = posting.Date,
            Text = posting.Text.Trim() is { Length: > 300 } t ? t[..300] : posting.Text.Trim(),
            ReferenceType = posting.ReferenceType,
            ReferenceId = posting.ReferenceId,
            ReferenceLabel = posting.ReferenceLabel,
            EventId = posting.EventId,
            ReversesId = reverses,
            Lines = [.. lines.Select(l => new JournalLine { AccountId = accounts[l.Account].Id, Debit = Math.Round(l.Debit, 2), Credit = Math.Round(l.Credit, 2) })],
        };
        db.JournalEntry.Add(entry);
        await db.SaveChangesAsync(ct);
        db.Publish(AccountingModule.Events.EntryPosted, 1, new EntryEventPayload(entry.Id, entry.Number, entry.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            entry.Text, debit, entry.ReferenceType, entry.ReferenceId));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (entry, null);
    }

    /// <summary>Reverses an entry with a new one of the opposite sides (dated today, or the entry's date when that is later).</summary>
    public async Task<(JournalEntry? Entry, string? Error)> ReverseAsync(long id, CancellationToken ct = default)
    {
        var entry = await db.JournalEntry.Include(e => e.Lines).ThenInclude(l => l.Account).FirstOrDefaultAsync(e => e.Id == id, ct);
        if (entry is null)
        {
            return (null, "Die Buchung gibt es nicht.");
        }

        if (entry.IsReversed || entry.ReversesId is not null)
        {
            return (null, "Diese Buchung ist schon storniert oder selbst ein Storno.");
        }

        var date = entry.EntryDate > Today ? entry.EntryDate : Today;
        var (reversal, error) = await PostAsync(new Posting(date, $"Storno Nr. {entry.Number}: {entry.Text}",
            [.. entry.Lines.Select(l => new PostingLine(l.Account!.Number, l.Credit, l.Debit))], entry.ReferenceType, entry.ReferenceId, entry.ReferenceLabel), entry.Id, ct);
        if (reversal is null)
        {
            return (null, error);
        }

        entry.IsReversed = true;
        await db.SaveChangesAsync(ct);
        return (reversal, null);
    }

    // ------------------------------------------------------------------------------------------------ reports

    public async Task<List<AccountBalance>> BalancesAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var accounts = await AccountsAsync(ct);
        var sums = await db.JournalLine.AsNoTracking()
            .Where(l => l.Entry!.EntryDate >= from && l.Entry.EntryDate <= to)
            .GroupBy(l => l.AccountId)
            .Select(g => new { g.Key, Debit = g.Sum(l => l.Debit), Credit = g.Sum(l => l.Credit) })
            .ToDictionaryAsync(x => x.Key, ct);
        return [.. accounts.Select(a => sums.TryGetValue(a.Id, out var s) ? new AccountBalance(a, s.Debit, s.Credit) : new AccountBalance(a, 0, 0))];
    }

    public async Task<List<LedgerLine>> LedgerAsync(long accountId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var account = await db.Account.AsNoTracking().FirstAsync(a => a.Id == accountId, ct);
        var debitSide = account.Type is AccountType.Asset or AccountType.Expense;
        var rows = await db.JournalLine.AsNoTracking().Include(l => l.Entry)
            .Where(l => l.AccountId == accountId && l.Entry!.EntryDate >= from && l.Entry.EntryDate <= to)
            .OrderBy(l => l.Entry!.EntryDate).ThenBy(l => l.Entry!.Number)
            .ToListAsync(ct);
        var balance = 0m;
        var result = new List<LedgerLine>();
        foreach (var l in rows)
        {
            balance += debitSide ? l.Debit - l.Credit : l.Credit - l.Debit;
            result.Add(new LedgerLine(l.Entry!, l.Debit, l.Credit, balance));
        }

        return result;
    }

    public static VatReport Vat(IEnumerable<AccountBalance> balances)
    {
        var list = balances.ToList();
        var output = list.Where(b => b.Account.Type == AccountType.Liability && b.Account.VatRate is > 0)
            .Select(b => (Rate: b.Account.VatRate!.Value, Base: list.Where(r => r.Account.Type == AccountType.Revenue && r.Account.VatRate == b.Account.VatRate).Sum(r => r.Balance), Tax: b.Balance))
            .Where(o => o.Base != 0 || o.Tax != 0)
            .ToList();
        var input = list.Where(b => b.Account.Type == AccountType.Asset && b.Account.VatRate is > 0)
            .Select(b => (Rate: b.Account.VatRate!.Value, Tax: b.Balance))
            .Where(i => i.Tax != 0)
            .ToList();
        return new VatReport(output, input);
    }

    public static (decimal Revenue, decimal Expense, decimal Profit) Profit(IEnumerable<AccountBalance> balances)
    {
        var list = balances.ToList();
        var revenue = list.Where(b => b.Account.Type == AccountType.Revenue).Sum(b => b.Balance);
        var expense = list.Where(b => b.Account.Type == AccountType.Expense).Sum(b => b.Balance);
        return (revenue, expense, revenue - expense);
    }
}

public static class Labels
{
    public static string Of(AccountType type) => type switch
    {
        AccountType.Asset => "Aktiv",
        AccountType.Liability => "Passiv",
        AccountType.Equity => "Eigenkapital",
        AccountType.Revenue => "Ertrag",
        _ => "Aufwand",
    };

    public static string Amount(decimal value) => value == 0 ? "" : Fmt.Number(value);
}
