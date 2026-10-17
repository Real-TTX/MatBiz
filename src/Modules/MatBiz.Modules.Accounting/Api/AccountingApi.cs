using MatBiz.Modules.Accounting.Data;
using MatBiz.Modules.Accounting.Services;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Accounting.Api;

public sealed record AccountDto(long Id, string Number, string Name, AccountType Type, decimal? VatRate);

public sealed record EntryLineDto(string Account, string AccountName, decimal Debit, decimal Credit);

public sealed record EntryDto(long Id, long Number, DateOnly EntryDate, string Text, string? ReferenceType, long? ReferenceId, string? ReferenceLabel,
    long? ReversesId, bool IsReversed, IReadOnlyList<EntryLineDto>? Lines)
{
    public static EntryDto Of(JournalEntry e, bool lines = true) => new(e.Id, e.Number, e.EntryDate, e.Text, e.ReferenceType, e.ReferenceId, e.ReferenceLabel, e.ReversesId, e.IsReversed,
        lines ? [.. e.Lines.Select(l => new EntryLineDto(l.Account?.Number ?? "", l.Account?.Name ?? "", l.Debit, l.Credit))] : null);
}

public sealed record BalanceDto(string Account, string Name, AccountType Type, decimal Debit, decimal Credit, decimal Balance);

public sealed record ReportDto(DateOnly From, DateOnly To, decimal Revenue, decimal Expense, decimal Profit, decimal OutputTax, decimal InputTax, decimal VatPayable,
    IReadOnlyList<BalanceDto> Balances);

public sealed record PostingInput(DateOnly? Date, string Text, IReadOnlyList<PostingLine> Lines);

/// <summary>The REST API of the books (below <c>/api/v1/accounting</c>): accounts, the journal, postings by hand, reversals, the report of a period.</summary>
public static class AccountingApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/accounts", async (AccountingService a, CancellationToken ct)
                => TypedResults.Ok((await a.AccountsAsync(ct)).Select(x => new AccountDto(x.Id, x.Number, x.Name, x.Type, x.VatRate)).ToList()))
            .RequirePermission(AccountingModule.Permissions.Read).WithName("accounting.accounts.list").WithSummary("Der Kontenrahmen.");

        api.MapGet("/entries", async (AccountingService a, DateOnly? from, DateOnly? to, int? take, CancellationToken ct) =>
            {
                var query = a.Entries().Include(e => e.Lines).ThenInclude(l => l.Account).AsQueryable();
                if (from is { } f)
                {
                    query = query.Where(e => e.EntryDate >= f);
                }

                if (to is { } t)
                {
                    query = query.Where(e => e.EntryDate <= t);
                }

                return TypedResults.Ok((await query.OrderByDescending(e => e.Number).Take(Math.Clamp(take ?? 100, 1, 1000)).ToListAsync(ct)).Select(e => EntryDto.Of(e)).ToList());
            })
            .RequirePermission(AccountingModule.Permissions.Read).WithName("accounting.entries.list").WithSummary("Das Journal, neueste zuerst (from, to, take).");

        api.MapPost("/entries", async Task<Results<Created<EntryDto>, ProblemHttpResult>> (PostingInput input, AccountingService a, CancellationToken ct) =>
            {
                var (entry, error) = await a.PostAsync(new Posting(input.Date ?? a.Today, input.Text ?? "", input.Lines ?? []), ct: ct);
                return entry is not null
                    ? TypedResults.Created($"/api/v1/accounting/entries/{entry.Id}", EntryDto.Of((await a.FindAsync(entry.Id, ct))!))
                    : TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: error ?? "Nichts gebucht.");
            })
            .RequirePermission(AccountingModule.Permissions.Book).WithName("accounting.entries.create").WithSummary("Einen Buchungssatz von Hand buchen (Soll = Haben).");

        api.MapPost("/entries/{id:long}/reverse", async Task<Results<Created<EntryDto>, ProblemHttpResult>> (long id, AccountingService a, CancellationToken ct) =>
            {
                var (entry, error) = await a.ReverseAsync(id, ct);
                return entry is not null
                    ? TypedResults.Created($"/api/v1/accounting/entries/{entry.Id}", EntryDto.Of((await a.FindAsync(entry.Id, ct))!))
                    : TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: error);
            })
            .RequirePermission(AccountingModule.Permissions.Book).WithName("accounting.entries.reverse").WithSummary("Eine Buchung stornieren (Gegenbuchung).");

        api.MapGet("/report", async (AccountingService a, DateOnly? from, DateOnly? to, CancellationToken ct) =>
            {
                var start = from ?? new DateOnly(a.Today.Year, 1, 1);
                var end = to ?? a.Today;
                var balances = await a.BalancesAsync(start, end, ct);
                var profit = AccountingService.Profit(balances);
                var vat = AccountingService.Vat(balances);
                return TypedResults.Ok(new ReportDto(start, end, profit.Revenue, profit.Expense, profit.Profit, vat.OutputTotal, vat.InputTotal, vat.Payable,
                    [.. balances.Where(b => b.Debit != 0 || b.Credit != 0).Select(b => new BalanceDto(b.Account.Number, b.Account.Name, b.Account.Type, b.Debit, b.Credit, b.Balance))]));
            })
            .RequirePermission(AccountingModule.Permissions.Read).WithName("accounting.report.get").WithSummary("Summen und Salden, Ergebnis und Umsatzsteuer eines Zeitraums (from, to).");
    }
}
