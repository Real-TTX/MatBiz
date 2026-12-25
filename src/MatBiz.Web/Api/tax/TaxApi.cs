using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Api.Tax;

/// <summary>
/// The API of the module under <c>/api/apps/v1/tax</c>. A period is <c>2026-11</c> or <c>2026-Q4</c>. The services check the rights; <c>RequireRight</c> only turns a caller away early.
/// </summary>
public sealed class TaxApi : IModuleApi
{
    public string ModuleId => ModuleIds.Tax;

    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        Rates(module);
        Cases(module);
        Returns(module);
        Statements(module);
    }

    private static void Rates(RouteGroupBuilder module)
    {
        module.MapGet("/rates", (TaxSettingsService settings, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await settings.RatesAsync(ct))))
            .RequireRight(TaxModule.Read)
            .Produces<IReadOnlyList<RateDto>>();

        module.MapPost("/rates", (RateInput input, TaxSettingsService settings, CancellationToken ct) => CompanyApi.Run(async () =>
            {
                var rate = await settings.SaveRateAsync(input, ct: ct);
                return Results.Created("/api/apps/v1/tax/rates/" + rate.Id!.Value.ToString("D"), rate);
            }))
            .RequireRight(TaxModule.Manage)
            .Produces<RateDto>(StatusCodes.Status201Created);

        module.MapPut("/rates/{id:guid}", (Guid id, RateInput input, long? revision, TaxSettingsService settings, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await settings.SaveRateAsync(input, id, revision, ct))))
            .RequireRight(TaxModule.Manage)
            .Produces<RateDto>();

        module.MapDelete("/rates/{id:guid}", (Guid id, long? revision, TaxSettingsService settings, CancellationToken ct) => CompanyApi.Run(async () =>
            {
                await settings.DeleteRateAsync(id, revision, ct);
                return Results.NoContent();
            }))
            .RequireRight(TaxModule.Manage)
            .Produces(StatusCodes.Status204NoContent);
    }

    private static void Cases(RouteGroupBuilder module)
    {
        module.MapGet("/cases", (TaxSettingsService settings, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await settings.CasesAsync(ct))))
            .RequireRight(TaxModule.Read)
            .Produces<IReadOnlyList<TaxCaseDto>>();

        module.MapPut("/cases/{key}", (string key, CaseSettingInput input, long? revision, TaxSettingsService settings, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await settings.SaveCaseAsync(key, input, revision, ct))))
            .RequireRight(TaxModule.Manage)
            .Produces<TaxCaseDto>();
    }

    private static void Returns(RouteGroupBuilder module)
    {
        module.MapGet("/vat-returns", (int year, VatReturnService returns, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await returns.ListAsync(year, ct))))
            .RequireRight(TaxModule.Read)
            .Produces<IReadOnlyList<VatReturnListDto>>();

        module.MapGet("/vat-returns/{period}", (string period, VatReturnService returns, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await returns.ComputeAsync(PeriodOf(period), ct))))
            .RequireRight(TaxModule.Read)
            .Produces<VatReturnDto>();

        module.MapGet("/vat-returns/{period}/fields/{field}/documents", (string period, string field, int? page, int? pageSize, bool? current, VatReturnService returns, CancellationToken ct) =>
                CompanyApi.Run(async () => Results.Ok(await returns.DocumentsAsync(PeriodOf(period), field, new PageQuery(page ?? 1, pageSize ?? PageQuery.DefaultPageSize), current ?? false, ct))))
            .RequireRight(TaxModule.Read)
            .Produces<VatDocumentsDto>();

        module.MapPost("/vat-returns/{period}/check", (string period, VatReturnService returns, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await returns.CheckAsync(PeriodOf(period), ct))))
            .RequireRight(TaxModule.Returns)
            .Produces<TaxCheckDto>();

        module.MapPost("/vat-returns/{period}/finalize", (string period, VatFinalizeInput? input, VatReturnService returns, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await returns.FinalizeAsync(PeriodOf(period), input, ct))))
            .RequireRight(TaxModule.Returns)
            .Produces<VatReturnDto>();

        module.MapPost("/vat-returns/{id:guid}/submitted", (Guid id, VatSubmittedInput input, VatReturnService returns, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await returns.MarkSubmittedAsync(id, input, ct))))
            .RequireRight(TaxModule.Returns)
            .Produces<VatReturnListDto>();

        module.MapGet("/vat-returns/{period}/csv", (string period, HttpContext http, VatReturnService returns, CancellationToken ct) => CompanyApi.Run(async () =>
            {
                var (name, content) = await returns.CsvAsync(PeriodOf(period), ct);
                return FileDownload.Result(http, new FileContent(new MemoryStream(content), name, "text/csv; charset=utf-8"));
            }))
            .RequireRight(TaxModule.Export)
            .Produces(StatusCodes.Status200OK, contentType: "text/csv");
    }

    private static void Statements(RouteGroupBuilder module)
    {
        module.MapGet("/recapitulative/{period}", (string period, TaxReportService reports, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await reports.RecapitulativeAsync(PeriodOf(period), ct))))
            .RequireRight(TaxModule.Read)
            .Produces<RecapitulativeDto>();

        module.MapGet("/oss/{period}", (string period, TaxReportService reports, CancellationToken ct) => CompanyApi.Run(async () =>
            {
                var quarter = PeriodOf(period);
                return quarter.Kind == TaxPeriodKind.Quarter ? Results.Ok(await reports.OssAsync(quarter.Year, quarter.Number, ct)) : throw Unknown();
            }))
            .RequireRight(TaxModule.Read)
            .Produces<OssDto>();

        module.MapGet("/small-business", (TaxReportService reports, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await reports.SmallBusinessAsync(ct))))
            .RequireRight(TaxModule.Read)
            .Produces<SmallBusinessDto>();
    }

    private static TaxPeriod PeriodOf(string text) => TaxPeriod.TryParse(text, out var period) ? period : throw Unknown();

    private static BizException Unknown() => new("period_invalid", "tax.Error.PeriodUnknown") { Field = "period" };
}
