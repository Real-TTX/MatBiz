using MatBiz.Assistant.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Http.Features;

namespace MatBiz.Web.Api.Assistant;

/// <summary>
/// The API of the assistant under <c>/api/apps/v1/assistant</c>: it answers suggestions and notes what a person did with them; nothing here writes into a record.
/// Without a connection every question is <c>409 assistant_not_connected</c>. The service checks the rights; <c>RequireRight</c> only turns a caller away early.
/// </summary>
public sealed class AssistantApi : IModuleApi
{
    /// <summary>The greatest request with a file: the file and the form around it.</summary>
    private const long RequestLimit = AssistantService.MaxFile + (1024 * 1024);

    public string ModuleId => ModuleIds.Assistant;

    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        module.MapGet("/status", (AssistantService assistant, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await assistant.StatusAsync(ct))))
            .RequireRight(AssistantRights.Use)
            .Produces<AssistantStatusDto>();

        module.MapPost("/suggestions/text", (TextSuggestionInput input, AssistantService assistant, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await assistant.SuggestTextAsync(input, ct))))
            .RequireRight(AssistantRights.Use)
            .Produces<TextSuggestionDto>();

        // the file comes as the form field "file"
        module.MapPost("/suggestions/document", (HttpRequest request, AssistantService assistant, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var (name, content) = await ReadAsync(request, ct);
            return Results.Ok(await assistant.RecognizeAsync(name, content, ct));
        }))
            .RequireRight(AssistantRights.Use)
            .WithMetadata(new BodyLimit(RequestLimit))
            .Produces<DocumentSuggestionDto>();

        module.MapGet("/proposals", (ProposalKind? kind, long? person, int? page, int? pageSize, AssistantService assistant, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await assistant.ProposalsAsync(new ProposalQuery(kind, person) { Page = page ?? 1, PageSize = pageSize ?? 0 }, ct))))
            .RequireRight(AssistantRights.Use)
            .Produces<PageResult<ProposalDto>>();

        module.MapPost("/proposals/{id:guid}/accept", (Guid id, AssistantService assistant, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await assistant.AcceptAsync(id, ct))))
            .RequireRight(AssistantRights.Use)
            .Produces<ProposalDto>();

        module.MapPost("/proposals/{id:guid}/discard", (Guid id, AssistantService assistant, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await assistant.DiscardAsync(id, ct))))
            .RequireRight(AssistantRights.Use)
            .Produces<ProposalDto>();
    }

    private static async Task<(string Name, byte[] Content)> ReadAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = RequestLimit;
        }

        try
        {
            if (!request.HasFormContentType || (await request.ReadFormAsync(ct)).Files.GetFile("file") is not { Length: > 0 } file)
            {
                throw NoFile();
            }

            if (file.Length > AssistantService.MaxFile)
            {
                throw new BizException("too_large", "files.Error.TooLarge", AssistantService.MaxFile / 1024 / 1024) { Field = "file" };
            }

            using var content = new MemoryStream((int)file.Length);
            await file.CopyToAsync(content, ct);
            return (file.FileName, content.ToArray());
        }
        catch (InvalidDataException)
        {
            // a form that is none
            throw NoFile();
        }
    }

    private static BizException NoFile() => new("required", "assistant.Error.FileRequired") { Field = "file" };
}
