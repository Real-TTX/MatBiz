using MatBiz.Modules.Transfer.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace MatBiz.Modules.Transfer.Api;

public sealed record TargetDto(string Type, string Label, string Module, IReadOnlyList<ImportField> Fields);

public sealed record SourceDto(string Type, string Label, string Module, IReadOnlyList<string> Columns);

/// <summary>
/// The REST API of import and export (below <c>/api/v1/transfer</c>): what can be imported and exported, a CSV export, and a whole file imported in one
/// go (<c>multipart/form-data</c> with <c>file</c>; <c>dryRun=true</c> only checks). The columns are matched by their headers.
/// </summary>
public static class TransferApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/targets", (TransferService transfer) => TypedResults.Ok(transfer.Targets.Select(t => new TargetDto(t.Type, t.Label, transfer.ModuleName(t.ModuleId), t.Fields)).ToList()))
            .RequirePermission(TransferModule.Permissions.Import)
            .WithName("transfer.targets.list")
            .WithSummary("Was importiert werden kann, mit den Spalten.");

        api.MapPost("/imports/{type}", ImportAsync)
            .RequirePermission(TransferModule.Permissions.Import)
            .DisableAntiforgery()
            .WithName("transfer.imports.create")
            .WithSummary("Eine CSV-Datei importieren (multipart: file; dryRun=true prüft nur).");

        api.MapGet("/sources", (TransferService transfer) => TypedResults.Ok(transfer.Sources.Select(s => new SourceDto(s.Type, s.Label, transfer.ModuleName(s.ModuleId), s.Columns)).ToList()))
            .RequirePermission(TransferModule.Permissions.Export)
            .WithName("transfer.sources.list")
            .WithSummary("Was exportiert werden kann.");

        api.MapGet("/exports/{type}", ExportAsync)
            .RequirePermission(TransferModule.Permissions.Export)
            .WithName("transfer.exports.get")
            .WithSummary("Eine Quelle als CSV (Semikolon, UTF-8).");
    }

    private static async Task<Results<Ok<ImportSummary>, ProblemHttpResult>> ImportAsync(string type, IFormFile? file, bool? dryRun, TransferService transfer, CancellationToken ct)
    {
        if (file is null)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Bitte eine CSV-Datei im Feld „file“ senden.");
        }

        await using var content = file.OpenReadStream();
        var (summary, error) = await transfer.ImportFileAsync(type, content, dryRun ?? false, ct);
        return summary is not null ? TypedResults.Ok(summary) : TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: error);
    }

    private static async Task<IResult> ExportAsync(string type, TransferService transfer, CancellationToken ct)
        => await transfer.ExportAsync(type, ct) is { } file
            ? Results.File(file.Content, "text/csv; charset=utf-8", file.FileName)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Diese Quelle gibt es nicht, oder es fehlt das Recht dafür.");
}
