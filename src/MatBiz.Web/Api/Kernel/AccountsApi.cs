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

        api.MapPost("/accounts", (AccountInput input, IAccounts accounts, IAccountInvitations invitations, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var account = await accounts.CreateAsync(input, ct);

            // K-24: with "invite" the invitation goes out at once; when it cannot be queued the account stays and the answer says why
            if (input.Invite && await invitations.InviteAsync(account.Id, ct) is { } reason)
            {
                return InviteFailed(reason, account.Id);
            }

            return Results.Created($"accounts/{account.Id}", await accounts.GetAsync(account.Id, ct) ?? account);
        }));

        // K-24: sends the invitation of an account without a password again (only an administrator); a password never goes through the API
        api.MapPost("/accounts/{id:guid}/invite", (Guid id, IAccounts accounts, IAccountInvitations invitations, CancellationToken ct) => CompanyApi.Run(async () =>
            await invitations.InviteAsync(id, ct) is { } reason ? InviteFailed(reason, id) : Results.Ok(await accounts.GetAsync(id, ct))));

        api.MapPut("/accounts/{id:guid}", (Guid id, AccountInput input, long? revision, IAccounts accounts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await accounts.SaveAsync(id, input, revision, ct))));

        api.MapPost("/accounts/{id:guid}/activate", (Guid id, IAccounts accounts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await accounts.SetActiveAsync(id, true, ct))));

        api.MapPost("/accounts/{id:guid}/deactivate", (Guid id, IAccounts accounts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await accounts.SetActiveAsync(id, false, ct))));

        return api;
    }

    /// <summary>The answer when an invitation could not be queued: 409 <c>invite_failed</c> with the reason and the account.</summary>
    private static IResult InviteFailed(string reason, Guid accountId) => Results.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "invite_failed",
        detail: reason,
        extensions: new Dictionary<string, object?> { ["code"] = "invite_failed", ["account"] = accountId });
}
