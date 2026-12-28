using MatBiz.Accounting.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Accounting;

/// <summary>
/// The API of the module "Buchhaltung" under <c>/api/apps/v1/accounting</c> (E-11): the same services as the pages. A change with an old <c>revision</c> is <c>409 conflict</c> with <c>current</c>. An
/// entry has no change and no deletion: <c>reverse</c> undoes it.
/// </summary>
public sealed class AccountingApi : IModuleApi
{
    public string ModuleId => ModuleIds.Accounting;

    /// <summary>
    /// Maps <c>GET</c>/<c>PUT books</c>, <c>GET</c>/<c>POST accounts</c>, <c>GET</c>/<c>PUT</c>/<c>DELETE accounts/{id}</c>, <c>GET rules</c>, <c>GET</c>/<c>PUT rules/{key}</c>, <c>GET</c>/<c>POST entries</c>,
    /// <c>GET entries/{id}</c>, <c>POST entries/{id}/reverse</c>, <c>GET unposted</c>, <c>GET unposted/{id}</c>, <c>POST unposted/{id}/retry</c>, <c>/dismiss</c>, <c>/reopen</c>, <c>POST unposted/retry</c>,
    /// <c>GET periods</c>, <c>POST periods/{year}/{month}/close</c>, <c>GET reports/balances</c>, <c>/ledger</c>, <c>/vat</c>, <c>/result</c>.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        module.MapGet("/books", async (BooksService books, CancellationToken ct) => Results.Ok(await books.GetAsync(ct))).RequireRight(AccountingRights.Read).Produces<BooksDto>();
        module.MapPut("/books", (BooksInput input, BooksService books, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await books.SaveAsync(input, ct)), async () => await books.GetAsync(ct)))
            .RequireRight(AccountingRights.Manage).Produces<BooksDto>();
        MapAccounts(module.MapGroup("/accounts"));
        MapRules(module.MapGroup("/rules"));
        MapEntries(module.MapGroup("/entries"));
        MapUnposted(module.MapGroup("/unposted"));
        MapPeriods(module.MapGroup("/periods"));
        MapReports(module.MapGroup("/reports"));
    }

    private static void MapAccounts(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, AccountService accounts, CancellationToken ct) =>
            Results.Ok(await accounts.ListAsync(ListRequests.Read(request, accounts.ListDefinition(), pageSize: true), ct)))
            .RequireRight(AccountingRights.Read).Produces<PageResult<LedgerAccountDto>>();

        group.MapGet("/{id:guid}", async (Guid id, AccountService accounts, CancellationToken ct) => await accounts.FindAsync(id, ct) is { } found ? Results.Ok(found) : NotFound())
            .RequireRight(AccountingRights.Read).Produces<LedgerAccountDto>();

        group.MapPost("/", (LedgerAccountInput input, AccountService accounts, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id, existing => accounts.FindAsync(existing, ct), () => accounts.SaveAsync(input, null, ct), a => $"accounting/accounts/{a.Id}"))
            .RequireRight(AccountingRights.Manage).Produces<LedgerAccountDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}", (Guid id, LedgerAccountInput input, AccountService accounts, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await accounts.SaveAsync(input, id, ct)), () => accounts.FindAsync(id, ct)))
            .RequireRight(AccountingRights.Manage).Produces<LedgerAccountDto>();

        group.MapDelete("/{id:guid}", (Guid id, long? revision, AccountService accounts, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () =>
                {
                    await accounts.DeleteAsync(id, revision, ct);
                    return Results.NoContent();
                },
                () => accounts.FindAsync(id, ct)))
            .RequireRight(AccountingRights.Manage);
    }

    private static void MapRules(RouteGroupBuilder group)
    {
        group.MapGet("/", async (PostingRuleService rules, CancellationToken ct) => Results.Ok(await rules.ListAsync(ct))).RequireRight(AccountingRights.Read).Produces<IReadOnlyList<PostingRuleDto>>();
        group.MapGet("/{key}", async (string key, PostingRuleService rules, CancellationToken ct) => Results.Ok(await rules.GetAsync(key, ct))).RequireRight(AccountingRights.Read).Produces<PostingRuleDto>();
        group.MapPut("/{key}", (string key, PostingRuleInput input, PostingRuleService rules, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await rules.SaveAsync(key, input, ct)), async () => await rules.GetAsync(key, ct)))
            .RequireRight(AccountingRights.Manage).Produces<PostingRuleDto>();
    }

    private static void MapEntries(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, JournalService journal, CancellationToken ct) =>
            Results.Ok(await journal.ListAsync(ListRequests.Read(request, await journal.ListDefinitionAsync(ct), pageSize: true), ct)))
            .RequireRight(AccountingRights.Read).Produces<PageResult<JournalEntryDto>>();

        group.MapGet("/{id:guid}", async (Guid id, JournalService journal, CancellationToken ct) => await journal.FindAsync(id, ct) is { } found ? Results.Ok(found) : NotFound())
            .RequireRight(AccountingRights.Read).Produces<JournalEntryDto>();

        group.MapPost("/", async (PostingInput input, JournalService journal, CancellationToken ct) => await journal.PostAsync(input, ct) is var entry ? Results.Created($"accounting/entries/{entry.Id}", entry) : NotFound())
            .RequireRight(AccountingRights.Book).Produces<JournalEntryDto>(StatusCodes.Status201Created);

        group.MapPost("/{id:guid}/reverse", async (Guid id, JournalService journal, CancellationToken ct) => Results.Ok(await journal.ReverseAsync(id, ct)))
            .RequireRight(AccountingRights.Book).Produces<JournalEntryDto>();
    }

    private static void MapUnposted(RouteGroupBuilder group)
    {
        group.MapGet("/", async (HttpRequest request, UnpostedService unposted, CancellationToken ct) =>
            Results.Ok(await unposted.ListAsync(ListRequests.Read(request, unposted.ListDefinition(), pageSize: true), ct)))
            .RequireRight(AccountingRights.Read).Produces<PageResult<UnpostedDto>>();

        group.MapGet("/{id:guid}", async (Guid id, UnpostedService unposted, CancellationToken ct) => await unposted.FindAsync(id, ct) is { } found ? Results.Ok(found) : NotFound())
            .RequireRight(AccountingRights.Read).Produces<UnpostedDto>();

        group.MapPost("/retry", async (UnpostedService unposted, CancellationToken ct) => Results.Ok(await unposted.RetryAllAsync(ct))).RequireRight(AccountingRights.Book).Produces<RetryResultDto>();
        group.MapPost("/{id:guid}/retry", async (Guid id, UnpostedService unposted, CancellationToken ct) => Results.Ok(await unposted.RetryAsync(id, ct)))
            .RequireRight(AccountingRights.Book).Produces<RetryResultDto>();

        group.MapPost("/{id:guid}/dismiss", (Guid id, DismissInput input, UnpostedService unposted, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await unposted.DismissAsync(id, input, ct)), () => unposted.FindAsync(id, ct)))
            .RequireRight(AccountingRights.Book).Produces<UnpostedDto>();

        group.MapPost("/{id:guid}/reopen", (Guid id, long? revision, UnpostedService unposted, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await unposted.ReopenAsync(id, revision, ct)), () => unposted.FindAsync(id, ct)))
            .RequireRight(AccountingRights.Book).Produces<UnpostedDto>();
    }

    private static void MapPeriods(RouteGroupBuilder group)
    {
        group.MapGet("/", async (int? year, PeriodService periods, BooksService books, CancellationToken ct) =>
            Results.Ok(await periods.ListAsync(year ?? (await books.GetAsync(ct)).FiscalYearStart.Year, ct))).RequireRight(AccountingRights.Read).Produces<IReadOnlyList<PeriodDto>>();

        group.MapPost("/{year:int}/{month:int}/close", async (int year, int month, PeriodService periods, CancellationToken ct) => Results.Ok(await periods.CloseAsync(year, month, ct)))
            .RequireRight(AccountingRights.Close).Produces<PeriodDto>();
    }

    private static void MapReports(RouteGroupBuilder group)
    {
        group.MapGet("/balances", async (DateOnly from, DateOnly to, LedgerReportService reports, CancellationToken ct) => Results.Ok(await reports.BalancesAsync(from, to, ct)))
            .RequireRight(AccountingRights.Read).Produces<BalancesDto>();

        group.MapGet("/ledger", async (Guid account, DateOnly from, DateOnly to, LedgerReportService reports, CancellationToken ct) =>
            await reports.LedgerAsync(account, from, to, ct: ct) is { } sheet ? Results.Ok(sheet) : NotFound())
            .RequireRight(AccountingRights.Read).Produces<LedgerDto>();

        group.MapGet("/vat", async (DateOnly from, DateOnly to, LedgerReportService reports, CancellationToken ct) => Results.Ok(await reports.VatAsync(from, to, ct)))
            .RequireRight(AccountingRights.Read).Produces<VatReportDto>();

        group.MapGet("/result", async (DateOnly from, DateOnly to, LedgerReportService reports, CancellationToken ct) => Results.Ok(await reports.ResultAsync(from, to, ct)))
            .RequireRight(AccountingRights.Read).Produces<ResultDto>();
    }

    private static IResult NotFound() => ApiProblems.Result(ApiCodes.NotFound, Text.T("accounting.Error.NotFound"));
}
