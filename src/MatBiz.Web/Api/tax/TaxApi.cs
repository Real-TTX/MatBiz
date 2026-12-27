using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Datev;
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
        Datev(module);
        Periods(module);
        Procedure(module);
        Audit(module);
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

    /// <summary>The export for DATEV. Settings and accounts are read by whoever exports or manages them: the services tell the two apart.</summary>
    private static void Datev(RouteGroupBuilder module)
    {
        module.MapGet("/datev/settings", (DatevSettingsService settings, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await settings.GetAsync(ct))))
            .RequireRight(TaxModule.Read)
            .Produces<DatevSettingsDto>();

        module.MapPut("/datev/settings", (DatevSettingsInput input, long? revision, DatevSettingsService settings, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await settings.SaveAsync(input, revision, ct))))
            .RequireRight(TaxModule.Manage)
            .Produces<DatevSettingsDto>();

        module.MapGet("/datev/accounts", (DatevSettingsService settings, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await settings.AccountsAsync(ct))))
            .RequireRight(TaxModule.Read)
            .Produces<IReadOnlyList<DatevAccountDto>>();

        module.MapPut("/datev/accounts", (IReadOnlyList<DatevAccountInput> accounts, DatevSettingsService settings, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await settings.SaveAccountsAsync(accounts, ct))))
            .RequireRight(TaxModule.Manage)
            .Produces<IReadOnlyList<DatevAccountDto>>();

        module.MapPost("/datev/accounts/template", (DatevTemplateInput input, DatevSettingsService settings, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await settings.ApplyTemplateAsync(input.Chart, input.Revision, ct))))
            .RequireRight(TaxModule.Manage)
            .Produces<IReadOnlyList<DatevAccountDto>>();

        module.MapGet("/datev/preview", (DateOnly from, DateOnly to, DatevSource[]? sources, bool? includeExported, DatevExportService exports, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await exports.PreviewAsync(new DatevRange(from, to, sources is { Length: > 0 } ? sources : null, includeExported ?? false), ct))))
            .RequireRight(TaxModule.Export)
            .Produces<DatevPreviewDto>();

        module.MapGet("/datev/exports", (int? page, int? pageSize, DatevExportService exports, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await exports.ListAsync(new PageQuery(page ?? 1, pageSize ?? PageQuery.DefaultPageSize), ct))))
            .RequireRight(TaxModule.Export)
            .Produces<PageResult<DatevExportDto>>();

        module.MapPost("/datev/exports", (DatevRange range, DatevExportService exports, CancellationToken ct) => CompanyApi.Run(async () =>
            {
                var export = await exports.CreateAsync(range, ct);
                return Results.Created("/api/apps/v1/tax/datev/exports/" + export.Id.ToString("D") + "/file", export);
            }))
            .RequireRight(TaxModule.Export)
            .Produces<DatevExportDto>(StatusCodes.Status201Created);

        module.MapGet("/datev/exports/{id:guid}/file", (Guid id, HttpContext http, DatevExportService exports, CancellationToken ct) => CompanyApi.Run(async () =>
            FileDownload.Result(http, await exports.FileAsync(id, ct))))
            .RequireRight(TaxModule.Export)
            .Produces(StatusCodes.Status200OK, contentType: "application/zip");
    }

    /// <summary>Closing months and the check of numbers and hashes. Who closes and who audits both may check: the services tell.</summary>
    private static void Periods(RouteGroupBuilder module)
    {
        module.MapGet("/locks", (int year, PeriodLockService locks, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await locks.ListAsync(year, ct))))
            .RequireRight(TaxModule.Read)
            .Produces<IReadOnlyList<PeriodLockDto>>();

        module.MapGet("/locks/next", (PeriodLockService locks, CancellationToken ct) => CompanyApi.Run(async () => await locks.NextAsync(ct) is { } next ? Results.Ok(next) : Results.NoContent()))
            .RequireRight(TaxModule.Read)
            .Produces<NextPeriodDto>()
            .Produces(StatusCodes.Status204NoContent);

        module.MapPost("/locks", (PeriodLockInput input, PeriodLockService locks, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await locks.LockAsync(input, ct))))
            .RequireRight(TaxModule.Lock)
            .Produces<PeriodLockDto>();

        module.MapGet("/locks/verify", (int? year, int? month, PeriodLockService locks, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await locks.VerifyAsync(year is { } y && month is { } m ? new PeriodLockInput(y, m) : null, ct))))
            .RequireRight(TaxModule.Read)
            .Produces<LockVerificationDto>();

        module.MapPost("/integrity", (DateOnly from, DateOnly to, IntegrityService integrity, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await integrity.CheckAsync(from, to, ct))))
            .RequireRight(TaxModule.Read)
            .Produces<IntegrityDto>();

        module.MapGet("/integrity", (int? page, int? pageSize, IntegrityService integrity, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await integrity.RunsAsync(new PageQuery(page ?? 1, pageSize ?? PageQuery.DefaultPageSize), ct))))
            .RequireRight(TaxModule.Read)
            .Produces<PageResult<IntegrityDto>>();

        module.MapPost("/integrity/confirmations", (IntegrityConfirmInput input, IntegrityService integrity, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await integrity.ConfirmAsync(input, ct))))
            .RequireRight(TaxModule.Lock)
            .Produces<IReadOnlyList<IntegrityConfirmationDto>>();

        module.MapGet("/integrity/confirmations", (DateOnly from, DateOnly to, IntegrityService integrity, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await integrity.ConfirmationsAsync(from, to, ct))))
            .RequireRight(TaxModule.Read)
            .Produces<IReadOnlyList<IntegrityConfirmationDto>>();

        module.MapGet("/retention", (RetentionService retention, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await retention.OverviewAsync(ct))))
            .RequireRight(TaxModule.Read)
            .Produces<RetentionDto>();
    }

    /// <summary>The procedure documentation. Who audits reads it, who manages the tax writes it: the service tells.</summary>
    private static void Procedure(RouteGroupBuilder module)
    {
        module.MapGet("/procedure", (ProcedureService procedure, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await procedure.OutlineAsync(ct))))
            .RequireRight(TaxModule.Read)
            .Produces<IReadOnlyList<ProcedureSectionDto>>();

        module.MapPut("/procedure/texts/{section}", (string section, ProcedureTextInput input, ProcedureService procedure, CancellationToken ct) => CompanyApi.Run(async () =>
            {
                await procedure.SaveTextAsync(section, input, ct);
                return Results.NoContent();
            }))
            .RequireRight(TaxModule.Manage)
            .Produces(StatusCodes.Status204NoContent);

        module.MapGet("/procedure/versions", (ProcedureService procedure, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await procedure.VersionsAsync(ct))))
            .RequireRight(TaxModule.Read)
            .Produces<IReadOnlyList<ProcedureVersionDto>>();

        module.MapPost("/procedure/versions", (ProcedureVersionInput? input, ProcedureService procedure, CancellationToken ct) => CompanyApi.Run(async () =>
            {
                var version = await procedure.GenerateAsync(input, ct);
                return Results.Created("/api/apps/v1/tax/procedure/versions/" + version.Id.ToString("D") + "/file", version);
            }))
            .RequireRight(TaxModule.Manage)
            .Produces<ProcedureVersionDto>(StatusCodes.Status201Created);

        module.MapGet("/procedure/versions/{id:guid}/file", (Guid id, HttpContext http, ProcedureService procedure, CancellationToken ct) => CompanyApi.Run(async () =>
            FileDownload.Result(http, await procedure.FileAsync(id, ct))))
            .RequireRight(TaxModule.Read)
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf");
    }

    /// <summary>The export for an auditor. It is written in the background: ask <c>GET …/{id}</c> until its state is <c>Done</c> or <c>Failed</c>.</summary>
    private static void Audit(RouteGroupBuilder module)
    {
        module.MapGet("/audit-exports", (int? page, int? pageSize, AuditExportService exports, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await exports.ListAsync(new PageQuery(page ?? 1, pageSize ?? PageQuery.DefaultPageSize), ct))))
            .RequireRight(TaxModule.Audit)
            .Produces<PageResult<AuditExportDto>>();

        module.MapPost("/audit-exports", (AuditExportInput input, AuditExportService exports, CancellationToken ct) => CompanyApi.Run(async () =>
            {
                var export = await exports.CreateAsync(input, ct);
                return Results.Accepted("/api/apps/v1/tax/audit-exports/" + export.Id.ToString("D"), export);
            }))
            .RequireRight(TaxModule.Audit)
            .Produces<AuditExportDto>(StatusCodes.Status202Accepted);

        module.MapGet("/audit-exports/{id:guid}", (Guid id, AuditExportService exports, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await exports.GetAsync(id, ct))))
            .RequireRight(TaxModule.Audit)
            .Produces<AuditExportDto>();

        module.MapGet("/audit-exports/{id:guid}/file", (Guid id, HttpContext http, AuditExportService exports, CancellationToken ct) => CompanyApi.Run(async () =>
            FileDownload.Result(http, await exports.FileAsync(id, ct))))
            .RequireRight(TaxModule.Audit)
            .Produces(StatusCodes.Status200OK, contentType: "application/zip");
    }

    private static TaxPeriod PeriodOf(string text) => TaxPeriod.TryParse(text, out var period) ? period : throw Unknown();

    private static BizException Unknown() => new("period_invalid", "tax.Error.PeriodUnknown") { Field = "period" };
}
