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
