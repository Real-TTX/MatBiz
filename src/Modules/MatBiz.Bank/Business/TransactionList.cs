using System.Globalization;
using MatBiz.Bank.Models;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBill.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Bank.Business;

/// <summary>The list of movements: its search, filters, sorts and columns. The fixed views of the page are values of <see cref="StateFilter"/>.</summary>
public static class TransactionList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "bank.transactions";

    /// <summary>The filter of the state (<c>state</c>).</summary>
    public const string StateFilter = "state";

    /// <summary>The filter of the account (<c>account</c>).</summary>
    public const string AccountFilter = "account";

    /// <summary>The filter of the direction (<c>direction</c>).</summary>
    public const string DirectionFilter = "direction";

    /// <summary>Money that came in.</summary>
    public const string In = "in";

    /// <summary>Money that went out.</summary>
    public const string Out = "out";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The definition in <paramref name="language"/> with the accounts one can choose.</summary>
    internal static ListDefinitionDto Definition(string language, IReadOnlyList<(Guid Id, string Name)> accounts)
    {
        var definition = Spec(null).Describe(language);
        return definition with
        {
            Filters =
            [
                .. definition.Filters.Where(f => f.Name != AccountFilter),
                new FilterDefinitionDto(AccountFilter, Text.In(language, "bank.Filter.Account"), [.. accounts.Select(a => new FilterOptionDto(a.Id.ToString("D"), a.Name))]) { AnyValue = true },
            ],
        };
    }

    /// <summary>What a request does to the movements; <paramref name="account"/> is the one it names.</summary>
    internal static ListSpec<BankTransaction> Spec(string? account) => new()
    {
        Id = Id,
        Title = "bank.Transactions.Title",
        PageSize = PageSize,
        Search = (rows, text) =>
        {
            var pattern = SqlLike.Contains(text);
            var iban = SqlLike.Contains(text.Replace(" ", string.Empty, StringComparison.Ordinal));

            // people look for an amount without its sign
            decimal? amount = Amount.TryParse(text, out var typed) && Math.Abs(typed) < 1_000_000_000_000m ? Math.Abs(typed) : null;
            return rows.Where(t => EF.Functions.ILike(t.CounterpartyName!, pattern, SqlLike.Escape) || EF.Functions.ILike(t.Purpose!, pattern, SqlLike.Escape)
                || EF.Functions.ILike(t.CounterpartyIban!, iban, SqlLike.Escape) || (amount != null && (t.Amount == amount || t.Amount == -amount)));
        },
        Filters =
        [
            new FilterSpec<BankTransaction>(StateFilter, "bank.Filter.State", [.. Enum.GetValues<BankTransactionState>().Select(s => new FilterOptionDto(s.ToString(), "bank.State." + s))], (rows, value) =>
                Enum.TryParse<BankTransactionState>(value, out var state) ? rows.Where(t => t.State == state) : rows),
            new FilterSpec<BankTransaction>(DirectionFilter, "bank.Filter.Direction", [new FilterOptionDto(In, "bank.Direction.In"), new FilterOptionDto(Out, "bank.Direction.Out")], (rows, value) =>
                value == In ? rows.Where(t => t.Amount > 0m) : rows.Where(t => t.Amount < 0m)),
            new FilterSpec<BankTransaction>(AccountFilter, "bank.Filter.Account", account is null ? [] : [new FilterOptionDto(account, "bank.Filter.Account")], (rows, value) =>
                Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) ? rows.Where(t => t.BankAccount.AppId == id) : rows.Where(t => false)),
        ],
        Sorts =
        [
            SortSpec<BankTransaction>.By("date", "bank.Sort.Date", t => t.BookingDate),
            SortSpec<BankTransaction>.By("amount", "bank.Sort.Amount", t => t.Amount),
            SortSpec<BankTransaction>.By("name", "bank.Sort.Name", t => t.CounterpartyName),
        ],
        DefaultSort = "date",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("name", "bank.Column.Name", Fixed: true),
            new ColumnSpec("date", "bank.Column.Date"),
            new ColumnSpec("purpose", "bank.Column.Purpose"),
            new ColumnSpec("account", "bank.Column.Account", Visible: false),
            new ColumnSpec("documents", "bank.Column.Documents"),
            new ColumnSpec("state", "bank.Column.State"),
            new ColumnSpec("amount", "bank.Column.Amount", Numeric: true),
        ],
    };
}
