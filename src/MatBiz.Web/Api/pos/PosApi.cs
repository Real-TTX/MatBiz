using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pos;
using MatBiz.Pos.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Api.Pos;

/// <summary>
/// The API of the tills under <c>/api/apps/v1/pos</c>. A sale needs the header <c>Idempotency-Key</c>: it is the key of the sale itself, so a client that lost the answer sends the
/// same again, also days later, and gets the sale it made. The services check the rights; <c>RequireRight</c> only turns a caller away early. Whoever looks at a till, its keys or a
/// shift (its takings and its difference) needs <c>pos.read</c>, also a caller that sells: the answer of a sale is a sale that is read.
/// </summary>
public sealed class PosApi : IModuleApi
{
    public string ModuleId => ModuleIds.Pos;

    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        Registers(module);
        Shifts(module);
        Sales(module);
    }

    private static void Registers(RouteGroupBuilder module)
    {
        module.MapGet("/registers", (RegisterService registers, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await registers.ListAsync(ct))))
            .RequireRight(PosRights.Read)
            .Produces<IReadOnlyList<PosRegisterDto>>();

        module.MapGet("/registers/{id:guid}", (Guid id, RegisterService registers, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await registers.FindAsync(id, ct) ?? throw NoRegister())))
            .RequireRight(PosRights.Read)
            .Produces<PosRegisterDto>();

        // the client chooses the id: a till that is not there yet is created
        module.MapPut("/registers/{id:guid}", (Guid id, PosRegisterInput input, long? revision, RegisterService registers, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () => Results.Ok(await registers.SaveAsync(input with { Id = id }, revision, create: await registers.FindAsync(id, ct) is null, ct)),
                () => registers.FindAsync(id, ct))))
            .RequireRight(PosRights.Manage)
            .Produces<PosRegisterDto>();

        module.MapGet("/registers/{id:guid}/keys", (Guid id, RegisterService registers, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await registers.KeysAsync(id, ct))))
            .RequireRight(PosRights.Read)
            .Produces<IReadOnlyList<PosKeyDto>>();

        module.MapPut("/registers/{id:guid}/keys", (Guid id, PosKeysInput input, RegisterService registers, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await registers.SaveKeysAsync(id, input, ct)), () => registers.FindAsync(id, ct))))
            .RequireRight(PosRights.Manage)
            .Produces<IReadOnlyList<PosKeyDto>>();

        module.MapPost("/registers/{id:guid}/shifts", (Guid id, PosOpenInput input, ShiftService shifts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await shifts.OpenAsync(id, input, ct))))
            .RequireRight(PosRights.Sell)
            .Produces<PosShiftDto>();
    }

    private static void Shifts(RouteGroupBuilder module)
    {
        module.MapGet("/shifts", (HttpRequest request, ShiftService shifts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await shifts.ListAsync(ListRequests.Read(request, await shifts.ListDefinitionAsync(ct), pageSize: true), ct))))
            .RequireRight(PosRights.Read)
            .Produces<PageResult<PosShiftDto>>();

        module.MapGet("/shifts/{id:guid}", (Guid id, ShiftService shifts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await shifts.FindAsync(id, ct) ?? throw new BizException("not_found", "pos.Error.ShiftNotFound"))))
            .RequireRight(PosRights.Read)
            .Produces<PosShiftDto>();

        module.MapGet("/shifts/{id:guid}/report", (Guid id, ShiftService shifts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await shifts.ReportAsync(id, ct))))
            .RequireRight(PosRights.Read)
            .Produces<PosShiftReportDto>();

        module.MapPost("/shifts/{id:guid}/cash-movements", (Guid id, PosCashInput input, ShiftService shifts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await shifts.MoveCashAsync(id, input, ct))))
            .RequireRight(PosRights.Close)
            .Produces<PosShiftDto>();

        module.MapPost("/shifts/{id:guid}/close", (Guid id, PosCloseInput input, ShiftService shifts, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await shifts.CloseAsync(id, input, ct))))
            .RequireRight(PosRights.Close)
            .Produces<PosShiftReportDto>();
    }

    private static void Sales(RouteGroupBuilder module)
    {
        module.MapGet("/sales", (HttpRequest request, SaleService sales, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await sales.ListAsync(ListRequests.Read(request, await sales.ListDefinitionAsync(ct), pageSize: true), ct))))
            .RequireRight(PosRights.Read)
            .Produces<PageResult<PosSaleListItem>>();

        // what a basket costs, what stops it and the change: nothing is saved
        module.MapPost("/sales/quote", (PosSaleInput input, SaleService sales, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await sales.QuoteAsync(input, ct: ct))))
            .RequireRight(PosRights.Sell)
            .Produces<PosQuoteDto>();

        module.MapPost("/sales", (PosSaleInput input, HttpRequest request, SaleService sales, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await sales.CompleteAsync(input, request.Headers[ApiHeaders.IdempotencyKey].ToString(), ct))))
            .RequireRight(PosRights.Sell)
            .Produces<PosSaleDto>();

        module.MapGet("/sales/{id:guid}", (Guid id, SaleService sales, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await sales.FindAsync(id, ct) ?? throw new BizException("not_found", "pos.Error.SaleNotFound"))))
            .RequireRight(PosRights.Read)
            .Produces<PosSaleDto>();

        module.MapPost("/sales/{id:guid}/cancel", (Guid id, PosCancelInput input, SaleService sales, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await sales.CancelAsync(id, input, ct))))
            .RequireRight(PosRights.Cancel)
            .Produces<PosSaleDto>();

        module.MapGet("/sales/{id:guid}/receipt.pdf", (Guid id, SaleService sales, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var file = await sales.ReceiptPdfAsync(id, ct);
            return Results.File(file.Content, file.ContentType, file.FileName);
        }))
            .RequireRight(PosRights.Read)
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf");
    }

    private static BizException NoRegister() => new("not_found", "pos.Error.RegisterNotFound");
}
