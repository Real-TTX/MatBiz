using MatBiz.Modules.Invoicing.Data;
using MatBiz.Modules.Invoicing.Services;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Invoicing.Api;

public sealed record InvoiceLineDto(long Id, int Position, long? ProductId, string? ProductNumber, string Description, decimal Quantity, string Unit, decimal UnitPrice,
    decimal DiscountPercent, decimal VatRate, decimal NetAmount, bool MarginScheme = false)
{
    public static InvoiceLineDto Of(InvoiceLine l) => new(l.Id, l.Position, l.ProductId, l.ProductNumber, l.Description, l.Quantity, l.Unit, l.UnitPrice, l.DiscountPercent, l.VatRate, l.NetAmount,
        l.MarginScheme);
}

public sealed record PaymentDto(long Id, DateOnly PaymentDate, decimal Amount, string? Method, string? Reference)
{
    public static PaymentDto Of(Payment p) => new(p.Id, p.PaymentDate, p.Amount, p.Method, p.Reference);
}

/// <summary>An invoice or a credit note as the API shows it (version 1 of the contract: fields may be added, never renamed or removed).</summary>
public sealed record InvoiceDto(long Id, InvoiceKind Kind, string? Number, InvoiceStatus Status, long CustomerId, string CustomerNumber, string CustomerName,
    DateOnly InvoiceDate, DateOnly? ServiceDate, DateOnly? DueDate, long? OrderId, string? OrderNumber, long? CancelsId, string Currency,
    decimal NetTotal, decimal VatTotal, decimal GrossTotal, decimal PaidAmount, decimal OpenAmount, bool IsOverdue,
    IReadOnlyList<InvoiceLineDto>? Lines, IReadOnlyList<PaymentDto>? Payments, string? AddressAddition = null, string? Street = null, string? PostalCode = null,
    string? City = null, string? Country = null, System.Text.Json.JsonElement? CustomFields = null)
{
    public static InvoiceDto Of(Invoice i, DateOnly today, bool details = true) => new(i.Id, i.Kind, i.Number, i.Status, i.CustomerId, i.CustomerNumber, i.CustomerName,
        i.InvoiceDate, i.ServiceDate, i.DueDate, i.OrderId, i.OrderNumber, i.CancelsId, i.Currency, i.NetTotal, i.VatTotal, i.GrossTotal, i.PaidAmount,
        InvoicingService.Open(i), InvoicingService.IsOverdue(i, today),
        details ? [.. i.Lines.OrderBy(l => l.Position).Select(InvoiceLineDto.Of)] : null, details ? [.. i.Payments.OrderBy(p => p.PaymentDate).Select(PaymentDto.Of)] : null,
        i.AddressAddition, i.Street, i.PostalCode, i.City, i.Country, MatBiz.Sdk.Contracts.CustomFieldPost.Element(i.CustomValues));
}

public sealed record InvoicePage(IReadOnlyList<InvoiceDto> Items, int Page, int PageSize, int Total);

public sealed record DraftInput(long? CustomerId, long? OrderId);

/// <summary>The REST API of invoicing (below <c>/api/v1/invoicing</c>): drafts (also from an order), lines, issuing, payments, cancelling.</summary>
public static class InvoicingApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/invoices", ListAsync).RequirePermission(InvoicingModule.Permissions.Read)
            .WithName("invoicing.invoices.list").WithSummary("Rechnungen und Gutschriften (kind, status, overdue, customerId, q, page, pageSize).");
        api.MapGet("/invoices/{id:long}", async Task<Results<Ok<InvoiceDto>, ProblemHttpResult>> (long id, InvoicingService s, CancellationToken ct)
                => await s.FindAsync(id, ct) is { } i ? TypedResults.Ok(InvoiceDto.Of(i, s.Today)) : NotFound())
            .RequirePermission(InvoicingModule.Permissions.Read).WithName("invoicing.invoices.get").WithSummary("Eine Rechnung mit Positionen und Zahlungen.");
        api.MapPost("/invoices", DraftAsync).RequirePermission(InvoicingModule.Permissions.Write)
            .WithName("invoicing.invoices.create").WithSummary("Einen Entwurf anlegen: für einen Kunden (customerId) oder aus einem Auftrag (orderId).");
        api.MapPost("/invoices/{id:long}/lines", async Task<Results<Ok<InvoiceDto>, ValidationProblem, ProblemHttpResult>> (long id, InvoiceLineInput input, InvoicingService s, CancellationToken ct)
                => Answer(await s.AddLineAsync(id, input, ct), await s.FindAsync(id, ct), s.Today))
            .RequirePermission(InvoicingModule.Permissions.Write).WithName("invoicing.lines.create").WithSummary("Eine Position an einen Entwurf anfügen.");
        api.MapPost("/invoices/{id:long}/issue", async Task<Results<Ok<InvoiceDto>, ValidationProblem, ProblemHttpResult>> (long id, InvoicingService s, CancellationToken ct)
                => Answer(await s.IssueAsync(id, ct), await s.FindAsync(id, ct), s.Today))
            .RequirePermission(InvoicingModule.Permissions.Issue).WithName("invoicing.invoices.issue").WithSummary("Den Entwurf ausstellen (Nummer, festschreiben).");
        api.MapPost("/invoices/{id:long}/payments", async Task<Results<Ok<InvoiceDto>, ValidationProblem, ProblemHttpResult>> (long id, PaymentInput input, InvoicingService s, CancellationToken ct)
                => Answer(await s.AddPaymentAsync(id, input, ct), await s.FindAsync(id, ct), s.Today))
            .RequirePermission(InvoicingModule.Permissions.Payments).WithName("invoicing.payments.create").WithSummary("Einen Zahlungseingang buchen.");
        api.MapPost("/invoices/{id:long}/cancel", async Task<Results<Ok<InvoiceDto>, ValidationProblem, ProblemHttpResult>> (long id, InvoicingService s, CancellationToken ct) =>
            {
                var result = await s.CancelAsync(id, ct);
                return result.Succeeded ? TypedResults.Ok(InvoiceDto.Of((await s.FindAsync(result.Value!.Id, ct))!, s.Today)) : Problem(result.Errors);
            })
            .RequirePermission(InvoicingModule.Permissions.Issue).WithName("invoicing.invoices.cancel").WithSummary("Mit einer Gutschrift stornieren; die Antwort ist die Gutschrift.");
    }

    private static async Task<Ok<InvoicePage>> ListAsync(InvoicingService invoicing, InvoiceKind? kind, InvoiceStatus? status, bool? overdue, long? customerId, string? q, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var number = Math.Max(1, page ?? 1);
        var today = invoicing.Today;
        var query = invoicing.Query();
        if (kind is { } k)
        {
            query = query.Where(i => i.Kind == k);
        }

        if (status is { } s)
        {
            query = query.Where(i => i.Status == s);
        }

        if (overdue is true)
        {
            query = query.Where(i => i.Kind == InvoiceKind.Invoice && (i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid) && i.DueDate < today);
        }

        if (customerId is { } c)
        {
            query = query.Where(i => i.CustomerId == c);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = SqlLike.Contains(q);
            query = query.Where(i => (i.Number != null && EF.Functions.ILike(i.Number, pattern, "\\")) || EF.Functions.ILike(i.CustomerName, pattern, "\\"));
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.Id).Skip((number - 1) * size).Take(size).ToListAsync(ct);
        return TypedResults.Ok(new InvoicePage([.. items.Select(i => InvoiceDto.Of(i, today, details: false))], number, size, total));
    }

    private static async Task<Results<Created<InvoiceDto>, ValidationProblem>> DraftAsync(DraftInput input, InvoicingService invoicing, CancellationToken ct)
    {
        var result = input.OrderId is { } orderId ? await invoicing.CreateFromOrderAsync(orderId, ct) : await invoicing.CreateDraftAsync(input.CustomerId ?? 0, ct);
        return result.Succeeded
            ? TypedResults.Created($"/api/v1/invoicing/invoices/{result.Value!.Id}", InvoiceDto.Of((await invoicing.FindAsync(result.Value.Id, ct))!, invoicing.Today))
            : Invalid(result.Errors);
    }

    private static Results<Ok<InvoiceDto>, ValidationProblem, ProblemHttpResult> Answer<T>(ChangeResult<T> result, Invoice? invoice, DateOnly today) where T : class
        => result.Succeeded && invoice is not null ? TypedResults.Ok(InvoiceDto.Of(invoice, today)) : Problem(result.Errors);

    private static Results<Ok<InvoiceDto>, ValidationProblem, ProblemHttpResult> Problem(IReadOnlyDictionary<string, string> errors)
        => errors.ContainsKey(string.Empty) ? NotFound() : Invalid(errors);

    private static ProblemHttpResult NotFound() => TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Die Rechnung wurde nicht gefunden.");

    private static ValidationProblem Invalid(IReadOnlyDictionary<string, string> errors)
        => TypedResults.ValidationProblem(errors.ToDictionary(e => e.Key.Length == 0 ? e.Key : char.ToLowerInvariant(e.Key[0]) + e.Key[1..], e => new[] { e.Value }),
            title: "Die Eingaben sind nicht gültig.");
}
