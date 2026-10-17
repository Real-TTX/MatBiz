using MatBiz.Modules.Reporting.Services;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace MatBiz.Modules.Reporting.Api;

/// <summary>The REST API of reporting (below <c>/api/v1/reporting</c>): the figures of a year.</summary>
public static class ReportingApi
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/years/{year:int}", async (int year, ReportingService reporting, CancellationToken ct)
                => year is < 2000 or > 2100 ? Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Das Jahr liegt zwischen 2000 und 2100.") : Results.Ok(await reporting.YearAsync(year, ct)))
            .RequirePermission(ReportingModule.Permissions.Read)
            .Produces<YearReport>()
            .WithName("reporting.years.get")
            .WithSummary("Umsatz, Auftragseingang und Zahlungen eines Jahres: Summen, Monate, beste Kunden, Vorjahr.");
    }
}
