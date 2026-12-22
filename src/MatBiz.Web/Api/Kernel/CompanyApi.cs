using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Domain.Companies;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The companies in the client API (K-02), relative to the group <c>/api/apps/v1</c> that K-16 builds with its key check and mounts every file of
/// <c>Api/Kernel</c> on: the same services as the pages. A change takes the revision the client saw as <c>?revision=</c>; another one stored now
/// answers <c>409</c> with code <c>conflict</c> and the current revision.
/// </summary>
public static class CompanyApi
{
    /// <summary>
    /// Maps <c>GET companies</c> (the companies of the person), <c>GET/PUT company</c>, <c>GET/POST company/bank-accounts</c>,
    /// <c>PUT/DELETE company/bank-accounts/{id}</c> and <c>GET/PUT/DELETE company/logo</c> (the body of <c>PUT</c> is the image itself).
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/companies", (IBizHost host, CompanyMemberService members, CancellationToken ct) => Run(async () =>
        {
            var actor = host.Actor;
            return actor.PersonId is { } personId
                ? Results.Ok(await members.ChoicesAsync(personId, actor.IsAdmin, ct))
                : Results.Ok(Array.Empty<CompanyChoiceDto>());
        }));

        api.MapGet("/company", (ICompanyReader reader, CancellationToken ct) => Run(async () => Results.Ok(await reader.CurrentAsync(ct))));

        api.MapPut("/company", (CompanyInput input, long? revision, ICompanyReader reader, CompanyService companies, CancellationToken ct) => Run(async () =>
        {
            var current = await reader.CurrentAsync(ct);
            return Results.Ok(await companies.SaveAsync(current.Id, input, revision, ct));
        }));

        api.MapGet("/company/bank-accounts", (CompanyService companies, CancellationToken ct) => Run(async () => Results.Ok(await companies.BankAccountsAsync(ct))));

        api.MapPost("/company/bank-accounts", (BankAccountInput input, CompanyService companies, CancellationToken ct) => Run(async () =>
        {
            var account = await companies.SaveBankAccountAsync(input with { Id = null }, revision: null, ct);
            return Results.Created($"company/bank-accounts/{account.Id}", account);
        }));

        api.MapPut("/company/bank-accounts/{id:guid}", (Guid id, BankAccountInput input, long? revision, CompanyService companies, CancellationToken ct) => Run(async () =>
            Results.Ok(await companies.SaveBankAccountAsync(input with { Id = id }, revision, ct))));

        api.MapDelete("/company/bank-accounts/{id:guid}", (Guid id, long? revision, CompanyService companies, CancellationToken ct) => Run(async () =>
        {
            await companies.DeleteBankAccountAsync(id, revision, ct);
            return Results.NoContent();
        }));

        api.MapGet("/company/logo", (CompanyService companies, CancellationToken ct) => Run(async () =>
            await companies.LogoAsync(ct) is { } logo ? Results.File(logo.Content, logo.ContentType) : Results.NotFound()));

        api.MapPut("/company/logo", (HttpRequest request, CompanyService companies, CancellationToken ct) => Run(async () =>
        {
            // one byte more than allowed is enough for the service to say "too large"; nobody reads an endless body
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while (buffer.Length <= LogoImage.MaxBytes && (read = await request.Body.ReadAsync(chunk, ct)) > 0)
            {
                buffer.Write(chunk, 0, read);
            }

            var logo = await companies.SetLogoAsync(buffer.ToArray(), ct);
            return Results.Ok(new { logo.ContentType, logo.Sha256, logo.Width, logo.Height });
        }));

        api.MapDelete("/company/logo", (CompanyService companies, CancellationToken ct) => Run(async () =>
        {
            await companies.RemoveLogoAsync(ct);
            return Results.NoContent();
        }));

        return api;
    }

    /// <summary>What a rule says, as problem details with its <c>code</c>: 403 forbidden, 404 not found or no company, 409 conflict (with the current revision), else 400.</summary>
    internal static async Task<IResult> Run(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (BizConflictException ex)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: ex.Code,
                detail: Text.T(ex.TextKey),
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code, ["currentRevision"] = ex.CurrentRevision });
        }
        catch (BizException ex)
        {
            var status = ex.Code switch
            {
                "forbidden" => StatusCodes.Status403Forbidden,
                "not_found" or "no_company" => StatusCodes.Status404NotFound,
                _ => StatusCodes.Status400BadRequest,
            };
            return Results.Problem(
                statusCode: status,
                title: ex.Code,
                detail: Text.T(ex.TextKey, [.. ex.Args]),
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code, ["field"] = ex.Field });
        }
    }
}
