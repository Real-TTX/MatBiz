using System.Text.Json;
using MatBiz.Bank.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Domain.Banking;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Http.Features;

namespace MatBiz.Web.Api.Bank;

/// <summary>
/// The API of accounts, statement files and movements under <c>/api/apps/v1/bank</c>. A file comes as the form field <c>file</c>, with the columns of a CSV file as JSON in
/// <c>mapping</c>; the answer of a preview names a <c>token</c>, and preview and import take that instead of the file as well (a JSON body). The services check the rights;
/// <c>RequireRight</c> only turns a caller away early.
/// </summary>
public sealed class BankApi : IModuleApi
{
    /// <summary>The greatest request with a file: the file and the form around it.</summary>
    private const long RequestLimit = StatementLimits.Bytes + (1024 * 1024);

    public string ModuleId => ModuleIds.Bank;

    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        Accounts(module);
        Imports(module);
        Transactions(module);
    }

    private static void Accounts(RouteGroupBuilder module)
    {
        module.MapGet("/accounts", (BankAccountService accounts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await accounts.ListAsync(ct))))
            .RequireRight(BankRights.Read)
            .Produces<IReadOnlyList<StatementAccountDto>>();

        module.MapPost("/accounts", (StatementAccountInput input, BankAccountService accounts, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(input.Id, id => accounts.FindAsync(id, ct), () => accounts.SaveAsync(input, create: true, ct: ct), a => "bank/accounts/" + a.Id)))
            .RequireRight(BankRights.Manage)
            .Produces<StatementAccountDto>(StatusCodes.Status201Created);

        module.MapGet("/accounts/{id:guid}", (Guid id, BankAccountService accounts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await accounts.FindAsync(id, ct) ?? throw NoAccount())))
            .RequireRight(BankRights.Read)
            .Produces<StatementAccountDto>();

        module.MapPut("/accounts/{id:guid}", (Guid id, StatementAccountInput input, long? revision, BankAccountService accounts, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await accounts.SaveAsync(input with { Id = id }, revision, ct: ct)), () => accounts.FindAsync(id, ct))))
            .RequireRight(BankRights.Manage)
            .Produces<StatementAccountDto>();

        // an account is only switched off: its movements stay
        module.MapDelete("/accounts/{id:guid}", (Guid id, long? revision, BankAccountService accounts, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await accounts.DeactivateAsync(id, revision, ct)), () => accounts.FindAsync(id, ct))))
            .RequireRight(BankRights.Manage)
            .Produces<StatementAccountDto>();
    }

    private static void Imports(RouteGroupBuilder module)
    {
        module.MapPost("/accounts/{id:guid}/imports/preview", (Guid id, HttpRequest request, StatementImportService imports, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var body = await ReadAsync(request, ct);
            return Results.Ok(body.Content is { } content
                ? await imports.PreviewAsync(id, content, body.FileName, body.Mapping, ct)
                : await imports.PreviewAsync(id, body.Token, body.Mapping, ct));
        }))
            .RequireRight(BankRights.Import)
            .WithMetadata(new BodyLimit(RequestLimit))
            .Produces<StatementPreviewDto>();

        module.MapPost("/accounts/{id:guid}/imports", (Guid id, HttpRequest request, StatementImportService imports, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var body = await ReadAsync(request, ct);
            return Results.Ok(body.Content is { } content
                ? await imports.ImportAsync(id, content, body.FileName, body.Mapping, ct)
                : await imports.ImportAsync(id, new StatementImportInput(body.Token, body.Mapping), ct));
        }))
            .RequireRight(BankRights.Import)
            .WithMetadata(new BodyLimit(RequestLimit))
            .Produces<StatementImportDto>();

        module.MapGet("/accounts/{id:guid}/imports", (Guid id, StatementImportService imports, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await imports.ImportsAsync(id, ct: ct))))
            .RequireRight(BankRights.Read)
            .Produces<IReadOnlyList<StatementImportDto>>();
    }

    private static void Transactions(RouteGroupBuilder module)
    {
        module.MapGet("/transactions", (HttpRequest request, MatchingService matching, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await matching.ListAsync(ListRequests.Read(request, await matching.ListDefinitionAsync(ct), pageSize: true), ct))))
            .RequireRight(BankRights.Read)
            .Produces<PageResult<BankTransactionDto>>();

        module.MapGet("/transactions/{id:guid}", (Guid id, MatchingService matching, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await matching.FindAsync(id, ct) ?? throw new BizException("not_found", "bank.Error.NotFound"))))
            .RequireRight(BankRights.Read)
            .Produces<BankTransactionDto>();

        // ?all=true names every open item after the suggestions, ?q= narrows them
        module.MapGet("/transactions/{id:guid}/candidates", (Guid id, bool? all, string? q, MatchingService matching, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await matching.CandidatesAsync(id, all ?? false, q, ct))))
            .RequireRight(BankRights.Read)
            .Produces<IReadOnlyList<BankMatchDto>>();

        // what the movement would settle of the named items: ?item=…&item=…
        module.MapGet("/transactions/{id:guid}/proposal", (Guid id, Guid[]? item, bool? discount, MatchingService matching, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await matching.ProposeAsync(id, item ?? [], discount ?? true, ct))))
            .RequireRight(BankRights.Read)
            .Produces<BankProposalDto>();

        module.MapPost("/transactions/{id:guid}/assign", (Guid id, BankAssignInput input, MatchingService matching, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await matching.AssignAsync(id, input.Allocations ?? [], ct))))
            .RequireRight(BankRights.Match)
            .Produces<BankTransactionDto>();

        module.MapPost("/transactions/{id:guid}/unassign", (Guid id, BankUnassignInput input, MatchingService matching, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await matching.UnassignAsync(id, input.AllocationId, input.Reason, ct))))
            .RequireRight(BankRights.Match)
            .Produces<BankTransactionDto>();

        module.MapPost("/transactions/{id:guid}/ignore", (Guid id, BankIgnoreInput input, MatchingService matching, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await matching.IgnoreAsync(id, input.Note, ct))))
            .RequireRight(BankRights.Match)
            .Produces<BankTransactionDto>();

        module.MapPost("/transactions/{id:guid}/reopen", (Guid id, MatchingService matching, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await matching.ReopenAsync(id, ct))))
            .RequireRight(BankRights.Match)
            .Produces<BankTransactionDto>();

        module.MapPost("/transactions/auto-match", (AutoMatchInput input, MatchingService matching, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await matching.AutoMatchAsync(accountId: input.AccountId, ct: ct))))
            .RequireRight(BankRights.Match)
            .Produces<AutoMatchDto>();
    }

    private static BizException NoAccount() => new("not_found", "bank.Error.AccountNotFound");

    /// <summary>The file of a form, or the token of a JSON body.</summary>
    private static async Task<(byte[]? Content, string? FileName, string? Token, CsvMappingDto? Mapping)> ReadAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = RequestLimit;
        }

        try
        {
            if (!request.HasFormContentType)
            {
                var input = request.HasJsonContentType() ? await request.ReadFromJsonAsync<StatementImportInput>(ct) : null;
                return (null, null, input?.Token ?? throw NoFile(), input.Mapping);
            }

            var form = await request.ReadFormAsync(ct);
            var mapping = form["mapping"].FirstOrDefault() is { Length: > 0 } json ? JsonSerializer.Deserialize<CsvMappingDto>(json, BizJson.Options) : null;
            if (form.Files.GetFile("file") is not { Length: > 0 } file)
            {
                return (null, null, form["token"].FirstOrDefault() ?? throw NoFile(), mapping);
            }

            if (file.Length > StatementLimits.Bytes)
            {
                throw new BizException("too_large", StatementProblem.TooLarge) { Field = "file" };
            }

            using var content = new MemoryStream((int)file.Length);
            await file.CopyToAsync(content, ct);
            return (content.ToArray(), file.FileName, null, mapping);
        }
        catch (JsonException)
        {
            throw new BizException("invalid", "bank.Error.Mapping") { Field = "mapping" };
        }
        catch (InvalidDataException)
        {
            // a form that is none
            throw NoFile();
        }
    }

    private static BizException NoFile() => new("required", "bank.Error.FileRequired") { Field = "file" };
}
