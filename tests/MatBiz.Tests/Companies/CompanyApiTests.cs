using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Companies;

/// <summary>
/// The endpoints of <see cref="CompanyApi"/>: K-16 mounts them in <c>/api/apps/v1</c> with its key check, so here they are checked by their
/// routes and through the services they call, step by step as a client would.
/// </summary>
[Collection(AppCollection.Name)]
public sealed class CompanyApiTests(BizFactory app)
{
    [Fact]
    public void The_api_maps_every_endpoint_of_the_package()
    {
        var builder = WebApplication.CreateSlimBuilder();

        // the services only have to be known, so the parameters bind as services and not as a body; nothing calls them
        builder.Services.AddScoped<IBizHost>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<CompanyService>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<CompanyMemberService>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<ICompanyReader>(_ => throw new InvalidOperationException());
        using var web = builder.Build();
        CompanyApi.Map(web.MapGroup("/api/apps/v1"));

        var routes = ((IEndpointRouteBuilder)web).DataSources
            .SelectMany(d => d.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                "DELETE /api/apps/v1/company/bank-accounts/{id:guid}",
                "DELETE /api/apps/v1/company/logo",
                "GET /api/apps/v1/companies",
                "GET /api/apps/v1/company",
                "GET /api/apps/v1/company/bank-accounts",
                "GET /api/apps/v1/company/logo",
                "POST /api/apps/v1/company/bank-accounts",
                "PUT /api/apps/v1/company",
                "PUT /api/apps/v1/company/bank-accounts/{id:guid}",
                "PUT /api/apps/v1/company/logo",
            ],
            routes);
    }

    [DatabaseFact]
    public async Task A_client_reads_and_changes_the_company_and_an_old_revision_is_a_conflict()
    {
        var person = Random.Shared.NextInt64(10_000, 1_000_000_000);
        var company = await app.CreateCompanyAsync("Api " + CompanyTests.Tag(), person);
        var client = TestActors.Person(company.Id, KernelRights.CompanyManage) with { PersonId = person };

        // GET companies, GET company
        var choices = await app.AsAsync(client, sp => sp.GetRequiredService<CompanyMemberService>().ChoicesAsync(person));
        Assert.Equal([company.AppId], choices.Select(c => c.Id));
        var current = await app.AsAsync(client, sp => sp.GetRequiredService<ICompanyReader>().CurrentAsync());

        // PUT company with the revision it read, then again with that old one
        var put = await app.AsAsync(client, sp => CompanyTests.Companies(sp).SaveAsync(current.Id, current.ToInput() with { City = "Kiel" }, current.Revision));
        Assert.Equal(("Kiel", current.Revision + 1), (put.City, put.Revision));
        var conflict = await Assert.ThrowsAsync<BizConflictException>(() =>
            app.AsAsync(client, sp => CompanyTests.Companies(sp).SaveAsync(current.Id, current.ToInput() with { City = "Bremen" }, current.Revision)));
        Assert.Equal(put.Revision, conflict.CurrentRevision);

        // POST, PUT and DELETE company/bank-accounts, with the revision of the account
        var posted = await app.AsAsync(client, sp => CompanyTests.Companies(sp).SaveBankAccountAsync(new(null, "Konto", null, "DE34200505501234567890", null, null), null));
        var changed = await app.AsAsync(client, sp => CompanyTests.Companies(sp).SaveBankAccountAsync(new(posted.Id, "Hauptkonto", null, posted.Iban, null, null), posted.Revision));
        Assert.Equal(("Hauptkonto", posted.Revision + 1), (changed.Label, changed.Revision));
        await Assert.ThrowsAsync<BizConflictException>(() =>
            app.AsAsync(client, sp => CompanyTests.Companies(sp).SaveBankAccountAsync(new(posted.Id, "Alt", null, posted.Iban, null, null), posted.Revision)));
        await Assert.ThrowsAsync<BizConflictException>(() => app.AsAsync(client, sp => CompanyTests.Companies(sp).DeleteBankAccountAsync(posted.Id, posted.Revision)));
        await app.AsAsync(client, sp => CompanyTests.Companies(sp).DeleteBankAccountAsync(posted.Id, changed.Revision));
        Assert.Empty(await app.AsAsync(client, sp => CompanyTests.Companies(sp).BankAccountsAsync()));
        Assert.Equal("not_found", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(client, sp => CompanyTests.Companies(sp).DeleteBankAccountAsync(posted.Id)))).Code);

        // PUT, GET and DELETE company/logo
        await app.AsAsync(client, sp => CompanyTests.Companies(sp).SetLogoAsync(CompanyTests.Png(16, 16)));
        Assert.Equal("image/png", (await app.AsAsync(client, sp => CompanyTests.Companies(sp).LogoAsync()))?.ContentType);
        await app.AsAsync(client, sp => CompanyTests.Companies(sp).RemoveLogoAsync());
        Assert.Null(await app.AsAsync(client, sp => CompanyTests.Companies(sp).LogoAsync()));
    }

    [DatabaseFact]
    public async Task The_endpoints_answer_over_http_with_problem_codes()
    {
        await using var own = BizFactory.With(services => services.AddSingleton<IStartupFilter, CompanyApiEndpoints>());
        var person = 4711L;
        var company = await own.CreateCompanyAsync("Http", person);
        var client = own.ClientAs(TestActors.Person(company.Id, KernelRights.CompanyManage) with { PersonId = person });
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");

        var choices = await client.GetJsonAsync<List<CompanyChoiceDto>>("/api/apps/v1/companies");
        Assert.Equal([company.AppId], choices.Select(c => c.Id));

        var current = await client.GetJsonAsync<CompanyDto>("/api/apps/v1/company");
        Assert.Equal((company.AppId, 1L), (current.Id, current.Revision));

        using (var put = await client.PutAsJsonAsync(new Uri("/api/apps/v1/company?revision=1", UriKind.Relative), current.ToInput() with { City = "Kiel" }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        using (var stale = await client.PutAsJsonAsync(new Uri("/api/apps/v1/company?revision=1", UriKind.Relative), current.ToInput() with { City = "Bremen" }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var problem = await stale.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(("conflict", 2L), (problem.GetProperty("code").GetString(), problem.GetProperty("currentRevision").GetInt64()));
        }

        using (var bad = await client.PostJsonAsync("/api/apps/v1/company/bank-accounts", new BankAccountInput(null, null, null, "DE00", null, null)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            var problem = await bad.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(("invalid_iban", "Iban"), (problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        using (var created = await client.PostJsonAsync("/api/apps/v1/company/bank-accounts", new BankAccountInput(null, "Konto", null, "DE34200505501234567890", null, null)))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        Assert.Single(await client.GetJsonAsync<List<BankAccountDto>>("/api/apps/v1/company/bank-accounts"));

        using (var logo = await client.PutAsync(new Uri("/api/apps/v1/company/logo", UriKind.Relative), new ByteArrayContent(CompanyTests.Png(8, 8))))
        {
            Assert.Equal(HttpStatusCode.OK, logo.StatusCode);
        }

        using (var image = await client.GetAsync(new Uri("/api/apps/v1/company/logo", UriKind.Relative)))
        {
            Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
        }

        // without the right: 403 with the code
        var reader = own.ClientAs(TestActors.Person(company.Id));
        using var forbidden = await reader.DeleteAsync(new Uri("/api/apps/v1/company/logo", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    /// <summary>Mounts <see cref="CompanyApi"/> in front of the app, as K-16 will in its group.</summary>
    private sealed class CompanyApiEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.MapWhen(
                c => c.Request.Path.StartsWithSegments("/api/apps/v1/company", StringComparison.Ordinal)
                     || c.Request.Path.StartsWithSegments("/api/apps/v1/companies", StringComparison.Ordinal),
                branch =>
                {
                    branch.UseRouting();
                    branch.UseEndpoints(e => CompanyApi.Map(e.MapGroup("/api/apps/v1")));
                });
            next(app);
        };
    }
}
