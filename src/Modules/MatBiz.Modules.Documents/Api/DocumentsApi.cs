using MatBiz.Modules.Documents.Data;
using MatBiz.Modules.Documents.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Documents.Api;

/// <summary>A document as the API shows it (version 1 of the contract: fields may be added, never renamed or removed).</summary>
public sealed record DocumentDto(
    long Id,
    string Title,
    DocumentKind Kind,
    string? Description,
    IReadOnlyList<string> Tags,
    int CurrentVersion,
    string FileName,
    string ContentType,
    long Size,
    DateTime CreateDate,
    DateTime UpdateDate,
    System.Text.Json.JsonElement? CustomFields = null)
{
    public static DocumentDto Of(Document d) => new(d.Id, d.Title, d.Kind, d.Description, d.Tags, d.CurrentVersion, d.FileName, d.ContentType, d.Size,
        DateTime.SpecifyKind(d.CreateDate, DateTimeKind.Utc), DateTime.SpecifyKind(d.UpdateDate, DateTimeKind.Utc),
        MatBiz.Sdk.Contracts.CustomFieldPost.Element(d.CustomValues));
}

public sealed record DocumentPage(IReadOnlyList<DocumentDto> Items, int Page, int PageSize, int Total);

public sealed record VersionDto(int Number, string FileName, string ContentType, long Size, string Sha256, string? Comment, DateTime CreateDate)
{
    public static VersionDto Of(DocumentVersion v) => new(v.Number, v.FileName, v.ContentType, v.Size, v.Sha256, v.Comment, DateTime.SpecifyKind(v.CreateDate, DateTimeKind.Utc));
}

/// <summary>
/// The REST API of the documents (below <c>/api/v1/documents</c>). Uploads are <c>multipart/form-data</c> with the field <c>file</c>; for the
/// cookie of the browser the platform checks the antiforgery token, a key needs none.
/// </summary>
public static class DocumentsApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/documents", ListAsync)
            .RequirePermission(DocumentsModule.Permissions.Read)
            .WithName("documents.documents.list")
            .WithSummary("Dokumente suchen und blättern (q, kind, page, pageSize).");

        api.MapGet("/documents/{id:long}", GetAsync)
            .RequirePermission(DocumentsModule.Permissions.Read)
            .WithName("documents.documents.get")
            .WithSummary("Ein Dokument lesen.");

        api.MapGet("/documents/{id:long}/versions", VersionsAsync)
            .RequirePermission(DocumentsModule.Permissions.Read)
            .WithName("documents.versions.list")
            .WithSummary("Die Versionen eines Dokuments, neueste zuerst.");

        api.MapGet("/documents/{id:long}/content", ContentAsync)
            .RequirePermission(DocumentsModule.Permissions.Read)
            .WithName("documents.documents.content")
            .WithSummary("Die Datei herunterladen (die aktuelle Version oder ?version=n).");

        api.MapPost("/documents", CreateAsync)
            .RequirePermission(DocumentsModule.Permissions.Write)
            .DisableAntiforgery()
            .WithName("documents.documents.create")
            .WithSummary("Ein Dokument hochladen (multipart: file, title, kind, description, tags, comment).");

        api.MapPost("/documents/{id:long}/versions", AddVersionAsync)
            .RequirePermission(DocumentsModule.Permissions.Write)
            .DisableAntiforgery()
            .WithName("documents.versions.create")
            .WithSummary("Eine neue Version hochladen (multipart: file, comment).");

        api.MapPut("/documents/{id:long}", UpdateAsync)
            .RequirePermission(DocumentsModule.Permissions.Write)
            .WithName("documents.documents.update")
            .WithSummary("Titel, Art, Beschreibung und Schlagwörter ändern.");

        api.MapDelete("/documents/{id:long}", DeleteAsync)
            .RequirePermission(DocumentsModule.Permissions.Delete)
            .WithName("documents.documents.delete")
            .WithSummary("Ein Dokument mit allen Versionen löschen.");
    }

    private static async Task<Ok<DocumentPage>> ListAsync(DocumentService documents, string? q, DocumentKind? kind, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var number = Math.Max(1, page ?? 1);
        var query = documents.Query();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = SqlLike.Contains(q);
            query = query.Where(d => EF.Functions.ILike(d.Title, pattern, "\\") || EF.Functions.ILike(d.FileName, pattern, "\\"));
        }

        if (kind is { } k)
        {
            query = query.Where(d => d.Kind == k);
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(d => d.UpdateDate).ThenBy(d => d.Id).Skip((number - 1) * size).Take(size).ToListAsync(ct);
        return TypedResults.Ok(new DocumentPage([.. items.Select(DocumentDto.Of)], number, size, total));
    }

    private static async Task<Results<Ok<DocumentDto>, ProblemHttpResult>> GetAsync(long id, DocumentService documents, CancellationToken ct)
        => await documents.FindAsync(id, ct) is { } d ? TypedResults.Ok(DocumentDto.Of(d)) : NotFound("Das Dokument");

    private static async Task<Results<Ok<List<VersionDto>>, ProblemHttpResult>> VersionsAsync(long id, DocumentService documents, CancellationToken ct)
        => await documents.FindAsync(id, ct) is { } d ? TypedResults.Ok(d.Versions.Select(VersionDto.Of).ToList()) : NotFound("Das Dokument");

    private static async Task<IResult> ContentAsync(long id, int? version, DocumentService documents, HttpContext http, CancellationToken ct)
    {
        if (await documents.OpenAsync(id, version, ct) is not { } file)
        {
            return NotFound("Die Datei");
        }

        http.Response.Headers.ETag = "\"" + file.Sha256 + "\"";
        return Results.File(file.Content, file.ContentType, file.FileName);
    }

    private static async Task<Results<Created<DocumentDto>, ValidationProblem>> CreateAsync(
        IFormFile? file, [FromForm] string? title, [FromForm] DocumentKind? kind, [FromForm] string? description, [FromForm] string? tags, [FromForm] string? comment,
        DocumentService documents, CancellationToken ct)
    {
        await using var content = file?.OpenReadStream();
        var input = new DocumentInput { Title = title, Kind = kind ?? DocumentKind.Other, Description = description, Tags = Split(tags) };
        var result = await documents.CreateAsync(input, file is null ? null : new Upload(file.FileName, file.Length, content!), comment, ct);
        return result.Succeeded
            ? TypedResults.Created($"/api/v1/documents/documents/{result.Value!.Id}", DocumentDto.Of(result.Value))
            : Invalid(result.Errors);
    }

    private static async Task<Results<Created<VersionDto>, ValidationProblem, ProblemHttpResult>> AddVersionAsync(
        long id, IFormFile? file, [FromForm] string? comment, DocumentService documents, CancellationToken ct)
    {
        await using var content = file?.OpenReadStream();
        var result = await documents.AddVersionAsync(id, file is null ? null : new Upload(file.FileName, file.Length, content!), comment, ct);
        if (result.Succeeded)
        {
            return TypedResults.Created($"/api/v1/documents/documents/{id}/content?version={result.Value!.Number}", VersionDto.Of(result.Value));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound("Das Dokument") : Invalid(result.Errors);
    }

    private static async Task<Results<Ok<DocumentDto>, ValidationProblem, ProblemHttpResult>> UpdateAsync(long id, DocumentInput input, DocumentService documents, CancellationToken ct)
    {
        var result = await documents.UpdateAsync(id, input, ct);
        if (result.Succeeded)
        {
            return TypedResults.Ok(DocumentDto.Of(result.Value!));
        }

        return result.Errors.ContainsKey(string.Empty) ? NotFound("Das Dokument") : Invalid(result.Errors);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(long id, DocumentService documents, CancellationToken ct)
        => await documents.DeleteAsync(id, ct) ? TypedResults.NoContent() : NotFound("Das Dokument");

    private static string[] Split(string? tags) => (tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static ProblemHttpResult NotFound(string what) => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: $"{what} wurde nicht gefunden.");

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => Camel(e.Key), e => new[] { e.Value }), title: "Die Eingaben sind nicht gültig.");

    private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
