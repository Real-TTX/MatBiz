using MatBiz.Accounting.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Accounting.Business;

/// <summary>The four reports of the books (E-11), read from the journal alone.</summary>
public sealed class LedgerReportService
{
    /// <summary>The lines of a sheet a page shows; the file has all.</summary>
    public const int SheetLines = 500;

    private readonly AccountingScope _scope;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal LedgerReportService(AccountingScope scope) => _scope = scope;

    /// <summary>The balances of the accounts that have something. Revenue and expenses begin each fiscal year at zero: what they came to before stands in a line of its own, so that both sides stay the same.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>period</c>.</exception>
    public async Task<BalancesDto> BalancesAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Check(from, to);
        var year = await YearStartAsync(from, ct);
        var sums = await _scope.Db.JournalLine.AsNoTracking().Where(l => l.Entry.EntryDate <= to).GroupBy(l => l.AccountId)
            .Select(g => new
            {
                Id = g.Key,
                Before = g.Sum(l => l.Entry.EntryDate < from ? l.Debit - l.Credit : 0m),
                Years = g.Sum(l => l.Entry.EntryDate < year ? l.Debit - l.Credit : 0m),
                Debit = g.Sum(l => l.Entry.EntryDate >= from ? l.Debit : 0m),
                Credit = g.Sum(l => l.Entry.EntryDate >= from ? l.Credit : 0m),
            }).ToListAsync(ct);
        var accounts = await _scope.Db.Account.AsNoTracking().ToDictionaryAsync(a => a.Id, ct);
        var earlier = 0m;
        List<AccountBalanceDto> rows = [];
        foreach (var sum in sums)
        {
            var account = accounts[sum.Id];
            var opening = sum.Before;
            if (Ledger.IsResult(account.Type))
            {
                opening -= sum.Years;
                earlier += sum.Years;
            }

            if (opening != 0m || sum.Debit != 0m || sum.Credit != 0m)
            {
                rows.Add(new AccountBalanceDto
                {
                    AccountId = account.AppId, Number = account.Number, Name = account.Name, Type = account.Type, Opening = opening, Debit = sum.Debit, Credit = sum.Credit, Closing = opening + sum.Debit - sum.Credit,
                });
            }
        }

        rows.Sort((a, b) => Ledger.CompareAccounts(a.Number, b.Number));
        if (earlier != 0m)
        {
            rows.Add(new AccountBalanceDto { Name = _scope.T("accounting.Reports.EarlierYears"), Type = LedgerAccountType.Equity, Opening = earlier, Closing = earlier });
        }

        return new BalancesDto(from, to, rows, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit));
    }

    /// <summary>The sheet of an account with the balance after each line; null when there is no such account.</summary>
    /// <param name="account">The account.</param>
    /// <param name="from">The first day.</param>
    /// <param name="to">The last day.</param>
    /// <param name="max">How many lines; null for all.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>period</c>.</exception>
    public async Task<LedgerDto?> LedgerAsync(Guid account, DateOnly from, DateOnly to, int? max = SheetLines, CancellationToken ct = default)
    {
        Check(from, to);
        if (await _scope.Db.Account.AsNoTracking().FirstOrDefaultAsync(a => a.AppId == account, ct) is not { } found)
        {
            return null;
        }

        var year = await YearStartAsync(from, ct);
        var all = _scope.Db.JournalLine.AsNoTracking().Where(l => l.AccountId == found.Id);
        var before = all.Where(l => l.Entry.EntryDate < from);
        if (Ledger.IsResult(found.Type))
        {
            before = before.Where(l => l.Entry.EntryDate >= year);
        }

        var opening = await before.SumAsync(l => l.Debit - l.Credit, ct);
        var within = all.Where(l => l.Entry.EntryDate >= from && l.Entry.EntryDate <= to);
        var sums = await within.GroupBy(l => 1).Select(g => new { Debit = g.Sum(l => l.Debit), Credit = g.Sum(l => l.Credit), Count = g.Count() }).FirstOrDefaultAsync(ct);
        var ordered = within.OrderBy(l => l.Entry.EntryDate).ThenBy(l => l.EntryId).ThenBy(l => l.Position)
            .Select(l => new { l.Entry.AppId, l.Entry.Number, l.Entry.EntryDate, l.Entry.Text, l.Entry.ReferenceLabel, l.Debit, l.Credit });
        var balance = opening;
        List<LedgerLineDto> lines = [];
        foreach (var line in await (max is { } limit ? ordered.Take(limit) : ordered).ToListAsync(ct))
        {
            balance += line.Debit - line.Credit;
            lines.Add(new LedgerLineDto
            {
                EntryId = line.AppId, EntryNumber = line.Number, Date = line.EntryDate, Text = line.Text, ReferenceLabel = line.ReferenceLabel, Debit = line.Debit, Credit = line.Credit, Balance = balance,
            });
        }

        return new LedgerDto
        {
            Account = AccountService.ToDto(found, true, await _scope.ProfileAsync(ct), _scope.Language), From = from, To = to, Opening = opening, Debit = sums?.Debit ?? 0m, Credit = sums?.Credit ?? 0m,
            Closing = opening + (sums?.Debit ?? 0m) - (sums?.Credit ?? 0m), Count = sums?.Count ?? 0, Lines = lines,
        };
    }

    /// <summary>The VAT per case and rate by the day the tax counts (S-01), so that it comes to what the documents of the time say.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>period</c>.</exception>
    public async Task<VatReportDto> VatAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Check(from, to);
        var sums = await _scope.Db.JournalLine.AsNoTracking().Where(l => l.TaxRole != null && l.Entry.TaxDay >= from && l.Entry.TaxDay <= to).GroupBy(l => new { l.TaxRole, l.TaxCase, l.TaxPercent })
            .Select(g => new { g.Key.TaxRole, g.Key.TaxCase, g.Key.TaxPercent, Amount = g.Sum(l => l.Debit - l.Credit) }).ToListAsync(ct);

        // whoever books a tax by hand does not say what it is on: a net amount of the documents alone beside it would be wrong
        var unknown = await _scope.Db.JournalLine.AsNoTracking()
            .Where(l => (l.TaxRole == LedgerTaxRole.SaleTax || l.TaxRole == LedgerTaxRole.PurchaseTax) && l.Entry.TaxDay >= from && l.Entry.TaxDay <= to
                && !l.Entry.Lines.Any(b => (b.TaxRole == LedgerTaxRole.SaleBase || b.TaxRole == LedgerTaxRole.PurchaseBase) && b.TaxCase == l.TaxCase && b.TaxPercent == l.TaxPercent))
            .Select(l => new { l.TaxCase, l.TaxPercent }).Distinct().ToListAsync(ct);
        var profile = await _scope.ProfileAsync(ct);
        decimal? Of(LedgerTaxRole role, string taxCase, decimal? percent) => sums.Find(s => s.TaxRole == role && s.TaxCase == taxCase && s.TaxPercent == percent)?.Amount;
        List<VatLineDto> lines = [];
        foreach (var (taxCase, percent) in sums.Select(s => (TaxCase: s.TaxCase!, s.TaxPercent)).Distinct())
        {
            // what the company sold stands on the credit side, what it bought on the debit side
            var (sold, bought) = (-Of(LedgerTaxRole.SaleBase, taxCase, percent), Of(LedgerTaxRole.PurchaseBase, taxCase, percent));
            var (owed, taken) = (-Of(LedgerTaxRole.SaleTax, taxCase, percent), Of(LedgerTaxRole.PurchaseTax, taxCase, percent));
            VatLineDto Line(LedgerTaxRole role, decimal? on, decimal tax) => new()
            {
                Role = role, TaxCase = taxCase, Percent = percent, Label = AccountingScope.CaseLabel(taxCase, percent, profile, _scope.Language),
                IsOss = profile.Case(taxCase)?.RateRule == TaxRateRule.Destination, Base = unknown.Exists(u => u.TaxCase == taxCase && u.TaxPercent == percent) ? null : on, Tax = tax,
            };
            if (owed is not null || sold is not null)
            {
                lines.Add(Line(LedgerTaxRole.SaleTax, sold ?? bought, owed ?? 0m));
            }

            if (taken is not null || (bought is not null && owed is null))
            {
                lines.Add(Line(LedgerTaxRole.PurchaseTax, bought, taken ?? 0m));
            }
        }

        // what was booked and undone in the same time says nothing
        lines.RemoveAll(l => l.Tax == 0m && l.Base is null or 0m);
        var order = profile.Cases.Select((c, i) => (c.Key, i)).ToDictionary(c => c.Key, c => c.i, StringComparer.Ordinal);
        lines = [.. lines.OrderBy(l => l.IsOss).ThenBy(l => l.Role).ThenBy(l => order.GetValueOrDefault(l.TaxCase, int.MaxValue)).ThenByDescending(l => l.Percent)];

        // what other EU countries get goes through the one-stop shop, a return of its own: it is not due here (S-01)
        var (sale, input) = (lines.Where(l => l.Role == LedgerTaxRole.SaleTax && !l.IsOss).Sum(l => l.Tax), lines.Where(l => l.Role == LedgerTaxRole.PurchaseTax).Sum(l => l.Tax));
        return new VatReportDto
        {
            From = from, To = to, Lines = lines, SaleTax = sale, InputTax = input, Payable = sale - input, OssTax = lines.Where(l => l.IsOss).Sum(l => l.Tax), HasMargin = lines.Exists(l => l.TaxCase == TaxCaseKeys.Margin),
            Unposted = await _scope.Db.Unposted.CountAsync(u => u.State == UnpostedState.Open && u.TaxDay >= from && u.TaxDay <= to, ct),
        };
    }

    /// <summary>What the company earned less what it spent.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>period</c>.</exception>
    public async Task<ResultDto> ResultAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Check(from, to);
        var sums = await _scope.Db.JournalLine.AsNoTracking()
            .Where(l => l.Entry.EntryDate >= from && l.Entry.EntryDate <= to && (l.Account.Type == LedgerAccountType.Revenue || l.Account.Type == LedgerAccountType.Expense))
            .GroupBy(l => new { l.Account.AppId, l.Account.Number, l.Account.Name, l.Account.Type }).Select(g => new { g.Key, Debit = g.Sum(l => l.Debit), Credit = g.Sum(l => l.Credit) }).ToListAsync(ct);
        List<ResultLineDto> lines =
        [
            .. sums.Select(s => new ResultLineDto(s.Key.AppId, s.Key.Number, s.Key.Name, s.Key.Type, Ledger.Balance(s.Key.Type, s.Debit, s.Credit))).Where(l => l.Amount != 0m)
                .OrderBy(l => l.Type).ThenBy(l => l.Number, Comparer<string>.Create(Ledger.CompareAccounts)),
        ];
        var (revenue, expense) = (lines.Where(l => l.Type == LedgerAccountType.Revenue).Sum(l => l.Amount), lines.Where(l => l.Type == LedgerAccountType.Expense).Sum(l => l.Amount));
        return new ResultDto(from, to, lines, revenue, expense, revenue - expense);
    }

    /// <summary>The first day of the fiscal year a day is in.</summary>
    public async Task<DateOnly> YearStartAsync(DateOnly day, CancellationToken ct = default) => DatevRules.FiscalYearStart(day, (await _scope.Datev.SetAsync(ct))?.FiscalYearStartMonth ?? 1);

    private void Check(DateOnly from, DateOnly to)
    {
        _scope.Demand(AccountingRights.Read);
        if (to < from)
        {
            throw AccountingScope.At("To", "period", "accounting.Error.Period");
        }
    }
}
