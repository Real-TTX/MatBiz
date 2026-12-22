using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Accounts;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The accounts in the client API (K-03), relative to the group <c>/api/apps/v1</c> that K-16 builds with its key check: the own profile and,
/// for an administrator, the accounts, all through <see cref="IAccounts"/>. A password and the second step never go through the API.
/// </summary>
public static class AccountsApi
{
    /// <summary>
    /// Maps <c>GET/PUT account</c> (the own profile), <c>GET/POST accounts</c>, <c>PUT accounts/{id}</c> (with <c>?revision=</c>) and
    /// <c>POST accounts/{id}/activate</c>, <c>…/deactivate</c>.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/account", (IAccounts accounts, CancellationToken ct) => CompanyApi.Run(async () =>
            await accounts.OwnAsync(ct) is { } own ? Results.Ok(own) : Results.Unauthorized()));

        api.MapPut("/account", (ProfileInput input, IAccounts accounts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await accounts.SaveOwnProfileAsync(input, ct))));

        api.MapGet("/accounts", (string? q, AccountRole? role, bool? active, int? page, int? pageSize, IAccounts accounts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await accounts.ListAsync(new AccountQuery(q, role, active, new PageQuery(page ?? 1, pageSize ?? PageQuery.DefaultPageSize)), ct))));

        api.MapPost("/accounts", (AccountInput input, IAccounts accounts, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var account = await accounts.CreateAsync(input, ct);
            return Results.Created($"accounts/{account.Id}", account);
        }));

        api.MapPut("/accounts/{id:guid}", (Guid id, AccountInput input, long? revision, IAccounts accounts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await accounts.SaveAsync(id, input, revision, ct))));

        api.MapPost("/accounts/{id:guid}/activate", (Guid id, IAccounts accounts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await accounts.SetActiveAsync(id, true, ct))));

        api.MapPost("/accounts/{id:guid}/deactivate", (Guid id, IAccounts accounts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await accounts.SetActiveAsync(id, false, ct))));

        return api;
    }
}
