using System.Globalization;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tax.Business;

/// <summary>The accounts of the company for other modules (<see cref="IDatevAccounts"/>), read once per call.</summary>
internal sealed class DatevAccounts(TaxScope scope, DatevSettingsService settings) : IDatevAccounts
{
    private (long Company, DatevBook Book)? _book;

    public bool Available => true;

    public async Task<DatevChart> ChartAsync(CancellationToken ct = default) => (await BookAsync(ct)).Setting.Chart;

    public async Task<DatevTarget?> RevenueAsync(string caseKey, decimal percent, CancellationToken ct = default) =>
        (await BookAsync(ct)).Plan.Find(DatevPurpose.Revenue, caseKey, percent, null, DatevInputTax.Deducted, out _);

    public async Task<DatevTarget?> ExpenseAsync(string? costCategory, string caseKey, decimal percent, DateOnly taxDay, CancellationToken ct = default) =>
        await BookAsync(ct) is var book ? book.Plan.Find(DatevPurpose.Expense, caseKey, percent, costCategory, book.InputTax(taxDay), out _) : null;

    public async Task<string?> MoneyAsync(string? paymentMethod, CancellationToken ct = default) => (await BookAsync(ct)).Plan.Plain(DatevPurpose.Money, paymentMethod);

    public async Task<string?> PartyAsync(Guid? contactAppId, DatevRole role, CancellationToken ct = default)
    {
        var book = await BookAsync(ct);
        if (book.Setting.PartyMode == DatevPartyMode.Individual && contactAppId is { } contact)
        {
            return await scope.Db.DatevParty.AsNoTracking().FirstOrDefaultAsync(p => p.ContactAppId == contact && p.Role == role, ct) is { } own
                ? own.Account.ToString(CultureInfo.InvariantCulture)
                : null;
        }

        return book.Plan.Plain(role == DatevRole.Debtor ? DatevPurpose.DebtorCollective : DatevPurpose.CreditorCollective);
    }

    public async Task<DatevAccountSet?> SetAsync(CancellationToken ct = default)
    {
        // whoever asks for all of it books with it: what changed since the last call counts
        _book = null;
        var book = await BookAsync(ct);
        return new DatevAccountSet(book.Setting.Chart, book.Setting.AccountLength, book.Setting.FiscalYearStartMonth, book.Plan, book.InputTax, await settings.NamerAsync(ct), book.Accounts.Any());
    }

    public async Task<bool> TakeTemplateAsync(DatevChart chart, CancellationToken ct = default)
    {
        _book = null;
        var book = await BookAsync(ct);
        if (book.Setting.Chart == DatevChart.None && !book.Accounts.Any() && chart != DatevChart.None)
        {
            await settings.ApplyTemplateAsync(chart, book.Rows.Sum(r => r.Revision), ct);
            _book = null;
            return true;
        }

        return book.Setting.Chart == chart;
    }

    public async Task<string?> AssignPartyAsync(Guid? contactAppId, DatevRole role, CancellationToken ct = default)
    {
        if (await PartyAsync(contactAppId, role, ct) is var known && (known is not null || contactAppId is null || (await BookAsync(ct)).Setting.PartyMode != DatevPartyMode.Individual))
        {
            return known;
        }

        // held as an export holds it: two of them never give the same number, and the settings are those of now
        await using var transaction = await scope.Db.Database.BeginTransactionAsync(ct);
        await settings.HoldAsync(ct);
        _book = null;
        var parties = new PartyBook(scope, await BookAsync(ct), keep: true);
        await parties.LoadAsync(ct);
        var account = parties.Of(contactAppId, role, null);
        if (parties.IsFull || account.Length == 0)
        {
            scope.Db.ChangeTracker.Clear();
            return null;
        }

        await scope.Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return account;
    }

    private async Task<DatevBook> BookAsync(CancellationToken ct)
    {
        var company = scope.RequireCompany();
        if (_book is not { } known || known.Company != company)
        {
            _book = known = (company, await settings.BookAsync(ct));
        }

        return known.Book;
    }
}
