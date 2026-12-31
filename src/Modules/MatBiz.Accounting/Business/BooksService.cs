using MatBiz.Accounting.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Accounting.Business;

/// <summary>
/// How the company keeps its books (E-11). It says it once, with the chart and the first day; nothing is booked before. The accounts are those of the DATEV settings (S-02): a chart is only offered when
/// they go by it, or when there are none yet and it can be taken over there too. There are charts for Germany only; a company elsewhere makes its own accounts and says which one takes what.
/// </summary>
public sealed class BooksService
{
    /// <summary>The country there are charts for.</summary>
    private const string ChartCountry = "DE";

    /// <summary>How many years back somebody can begin.</summary>
    private const int YearsBack = 10;

    /// <summary>The digits of an account when nobody says anything else.</summary>
    private const int DefaultLength = 4;

    /// <summary>The rights it takes to give the DATEV settings their accounts.</summary>
    private static readonly string[] TaxRights = ["tax.read", "tax.manage"];

    private readonly AccountingScope _scope;
    private readonly Booker _booker;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal BooksService(AccountingScope scope, Booker booker) => (_scope, _booker) = (scope, booker);

    /// <summary>How the books are kept, and what the company can choose while nobody set them up.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<BooksDto> GetAsync(CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        var company = await _scope.CompanyAsync(ct);
        var set = await _scope.Datev.SetAsync(ct);
        var books = await _scope.BooksAsync(ct);
        return new BooksDto
        {
            IsSetUp = books is not null,
            Revision = books?.Revision ?? 0,
            Chart = books?.Chart ?? DatevChart.None,
            Charts = books is not null ? [books.Chart] : Offered(company.Country, set),
            BookFrom = books?.BookFrom,
            AutoPost = books?.AutoPost ?? false,
            FiscalYearStart = DatevRules.FiscalYearStart(await _scope.TodayAsync(ct), set?.FiscalYearStartMonth ?? 1),
            ClosedUntil = await _scope.ClosedUntilAsync(ct),
            Unposted = await _scope.Db.Unposted.CountAsync(u => u.State == UnpostedState.Open, ct),
            Currency = company.Currency,
            HasCharts = company.Country == ChartCountry,
            CanTakeTemplate = set?.HasAccounts == true || Array.TrueForAll(TaxRights, _scope.May),
        };
    }

    private static IReadOnlyList<DatevChart> Offered(string country, DatevAccountSet? set) =>
        country != ChartCountry || set is null ? [DatevChart.None]
        : set.Chart != DatevChart.None ? [set.Chart, DatevChart.None]
        : set.HasAccounts ? [DatevChart.None]
        : [DatevChart.Skr03, DatevChart.Skr04, DatevChart.None];

    /// <summary>Sets the books up, or changes the first day and whether records are booked by themselves. What the company did since the first day is booked right away.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>conflict</c>, at their fields <c>chart_unknown</c>, <c>chart_fixed</c>, <c>tax_rights</c>, <c>book_from</c>, <c>book_from_later</c>, <c>books_closed</c>.
    /// </exception>
    public async Task<BooksDto> SaveAsync(BooksInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(AccountingRights.Read, AccountingRights.Manage);
        var today = await _scope.TodayAsync(ct);
        if (input.BookFrom is { } day && (day < today.AddYears(-YearsBack) || day > today.AddYears(1)))
        {
            throw AccountingScope.At(nameof(input.BookFrom), "book_from", "accounting.Error.BookFrom", today.AddYears(-YearsBack), today.AddYears(1));
        }

        var books = await _scope.BooksAsync(ct);
        if (books is null)
        {
            await SetUpAsync(input, ct);
        }
        else
        {
            await ChangeAsync(input, ct);
        }

        await _booker.CatchUpAsync(null, null, ct);
        return await GetAsync(ct);
    }

    private async Task SetUpAsync(BooksInput input, CancellationToken ct)
    {
        var company = await _scope.CompanyAsync(ct);
        if (!Offered(company.Country, await _scope.Datev.SetAsync(ct)).Contains(input.Chart))
        {
            throw AccountingScope.At(nameof(input.Chart), "chart_unknown", "accounting.Error.ChartUnknown");
        }

        if (input.Chart != DatevChart.None)
        {
            if ((await _scope.Datev.SetAsync(ct))?.Chart != input.Chart && !Array.TrueForAll(TaxRights, _scope.May))
            {
                throw AccountingScope.At(nameof(input.Chart), "tax_rights", "accounting.Error.TaxRights");
            }

            if (!await _scope.Datev.TakeTemplateAsync(input.Chart, ct))
            {
                throw AccountingScope.At(nameof(input.Chart), "chart_unknown", "accounting.Error.ChartUnknown");
            }
        }

        var set = await _scope.Datev.SetAsync(ct);
        var profile = await _scope.ProfileAsync(ct);
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await _scope.HoldAsync(ct);
        if (await db.Books.AnyAsync(ct))
        {
            // somebody else was faster, or it was pressed twice: the books are there
            return;
        }

        var length = set?.AccountLength ?? DefaultLength;
        db.Add(new Books
        {
            Chart = input.Chart, AccountLength = length, AutoPost = input.AutoPost, BookFrom = input.BookFrom ?? DatevRules.FiscalYearStart(await _scope.TodayAsync(ct), set?.FiscalYearStartMonth ?? 1),
        });
        AddChart(input.Chart, length, profile, company.Language);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task ChangeAsync(BooksInput input, CancellationToken ct)
    {
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await _scope.HoldAsync(ct);
        var books = await db.Books.FirstAsync(ct);
        db.ExpectRevision(books, input.Revision);
        if (input.Chart != books.Chart)
        {
            throw AccountingScope.At(nameof(input.Chart), "chart_fixed", "accounting.Error.ChartFixed");
        }

        if (input.BookFrom is { } from && from != books.BookFrom)
        {
            if (from > books.BookFrom)
            {
                throw AccountingScope.At(nameof(input.BookFrom), "book_from_later", "accounting.Error.BookFromLater", books.BookFrom);
            }

            if (await _scope.ClosedUntilAsync(ct) is { } closed)
            {
                throw AccountingScope.At(nameof(input.BookFrom), "books_closed", "accounting.Error.BooksClosed", closed);
            }

            books.BookFrom = from;
        }

        books.AutoPost = input.AutoPost;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>The accounts of a chart with what they mean for the VAT, and which of them take its taxes.</summary>
    private void AddChart(DatevChart chart, int length, TaxProfile profile, string language)
    {
        string Name(string name) => Text.In(language, "accounting.Account." + name);
        foreach (var same in DatevCharts.Of(chart).GroupBy(a => a.Account))
        {
            var first = same.First();
            var personal = DatevAccountPlan.IsPersonal(first.Slot.Purpose);
            var tax = TaxOf([.. same.Select(a => a.Slot)], profile);
            _scope.Db.Add(new Account
            {
                Number = DatevAccountPlan.Fit(first.Account, length + (personal ? 1 : 0))!, Name = Name(first.Name), Type = TypeOf(first.Slot.Purpose), TaxRole = tax?.Role, TaxCase = tax?.TaxCase, TaxPercent = tax?.Percent,
                IsSystem = true,
            });
        }

        foreach (var own in DatevCharts.LedgerOf(chart))
        {
            var account = new Account
            {
                Number = DatevAccountPlan.Fit(own.Account, length)!, Name = Name(own.Name), Type = own.Type, TaxRole = own.Tax?.Role, TaxCase = own.Tax?.TaxCase, TaxPercent = own.Tax?.Percent, IsSystem = true,
            };
            _scope.Db.Add(account);
            if (own.Tax is { } tax)
            {
                _scope.Db.Add(new PostingRule { Place = tax.Key, Account = account });
            }
        }
    }

    /// <summary>What an account means for the VAT when all its places agree; an amount somebody books on it by hand counts there.</summary>
    internal static LedgerTax? TaxOf(IReadOnlyList<DatevSlot> slots, TaxProfile profile)
    {
        var first = slots[0];
        if (first.CaseKey is not { } taxCase || slots.Any(s => s.CaseKey != taxCase))
        {
            return null;
        }

        LedgerTaxRole? role = first.Purpose switch
        {
            DatevPurpose.Revenue or DatevPurpose.DiscountGranted => LedgerTaxRole.SaleBase,
            DatevPurpose.Expense or DatevPurpose.DiscountReceived => LedgerTaxRole.PurchaseBase,
            _ => null,
        };
        var percent = slots.All(s => s.Percent == first.Percent) ? first.Percent : null;
        return role is { } of ? new LedgerTax(of, taxCase, percent ?? (profile.Case(taxCase)?.RateRule == TaxRateRule.None ? 0m : null)) : null;
    }

    /// <summary>
    /// What an amount booked on <paramref name="account"/> by hand means for the VAT. Once <paramref name="places"/> lead there with another case or rate than the account names, it says nothing any more. An
    /// account no place names with a case has what a person chose.
    /// </summary>
    internal static LedgerTax? TaxOf(Account account, IReadOnlyList<DatevSlot> places, TaxProfile profile)
    {
        var tax = account.Tax;
        var named = places.Where(p => p.Purpose is DatevPurpose.Revenue or DatevPurpose.DiscountGranted or DatevPurpose.Expense or DatevPurpose.DiscountReceived).ToList();
        return tax is not { Role: LedgerTaxRole.SaleBase or LedgerTaxRole.PurchaseBase } || !named.Exists(p => p.CaseKey is not null) ? tax
            : TaxOf(named, profile) is { } said && said.Role == tax.Role && said.TaxCase == tax.TaxCase && (said.Percent ?? 0m) == (tax.Percent ?? 0m) ? tax
            : null;
    }

    private static LedgerAccountType TypeOf(DatevPurpose purpose) => purpose switch
    {
        DatevPurpose.Money or DatevPurpose.DebtorCollective => LedgerAccountType.Asset,
        DatevPurpose.CreditorCollective => LedgerAccountType.Liability,
        DatevPurpose.Revenue or DatevPurpose.DiscountGranted or DatevPurpose.Fee => LedgerAccountType.Revenue,
        _ => LedgerAccountType.Expense,
    };

    /// <summary>What the chart calls the account of a place; null when the company assigned another one there.</summary>
    internal static string? NameOf(DatevChart chart, DatevSlot slot, string account, string language) =>
        DatevCharts.Of(chart).FirstOrDefault(a => a.Slot == slot && DatevAccountPlan.Fit(a.Account, account.Length) == account) is { Name.Length: > 0 } known ? Text.In(language, "accounting.Account." + known.Name) : null;
}
