using System.Net;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Accounts;

/// <summary>Who acts after the sign-in (K-03): the person of the session in its company; the administration of accounts only for administrators.</summary>
[Collection(AppCollection.Name)]
public sealed class ActorTests(BizFactory app)
{
    /// <summary>The pages of K-03 for an administrator.</summary>
    public static TheoryData<string> AdminPages => new()
    {
        "/Account/Profile", "/Account/Security", "/Settings/Users", "/Settings/Users?q=admin&role=admin&status=active", "/Settings/Users/Edit", "/Settings/Security",
    };

    [DatabaseFact]
    public async Task A_request_with_a_session_acts_as_its_person_in_its_company()
    {
        await app.EnsureAdministratorAsync();
        var company = await app.CreateCompanyAsync("Akteur " + Guid.NewGuid().ToString("N")[..6]);
        var account = await app.CreateAccountAsync(companies: company);
        var client = await app.LoginAsync(account.Email);

        var seen = await client.GetJsonAsync<ActorSeen>(ActorProbe.Path);

        Assert.Equal((account.PersonId, company.Id, false, "Browser"), (seen.PersonId, seen.CompanyId, seen.IsAdmin, seen.Channel));
        Assert.StartsWith("Person ", seen.DisplayName, StringComparison.Ordinal);
        // K-04: a new member of a company has the role "Mitarbeit" there
        Assert.Equal([MatBiz.Sample.SampleModule.NotesExport, MatBiz.Sample.SampleModule.NotesRead, MatBiz.Sample.SampleModule.NotesWrite], seen.Rights.Where(r => r.StartsWith("sample.", StringComparison.Ordinal)));

        // the same browser after the sign-out is nobody
        using (await client.LogoutAsync())
        {
        }

        var nobody = await client.GetJsonAsync<ActorSeen>(ActorProbe.Path);
        Assert.Equal((null, null), (nobody.PersonId, nobody.CompanyId));

        // the language of the account wins over the browser's
        var english = await app.LoginAsync(account.Email);
        await app.AsAsync(TestActors.Member(account.PersonId), sp => sp.GetRequiredService<IAccounts>().SaveOwnProfileAsync(new ProfileInput { Name = "Pat", Language = "en" }));
        Assert.Contains("lang=\"en\"", await english.TextAsync("/Account/Profile"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_user_does_not_reach_the_administration()
    {
        await app.EnsureAdministratorAsync();
        var user = await app.LoginAsync((await app.CreateAccountAsync()).Email);
        var admin = await app.LoginAsync((await app.CreateAccountAsync(role: AccountRole.Admin)).Email);
        var nobody = app.NewClient();

        foreach (var page in new[] { "/Settings/Users", "/Settings/Users/Edit", "/Settings/Security" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await user.VisitAsync(page)).Status);
            Assert.Equal(HttpStatusCode.Redirect, (await nobody.VisitAsync(page)).Status);
            Assert.Equal(HttpStatusCode.OK, (await admin.VisitAsync(page)).Status);
        }

        // nor through the services behind the API
        var forbidden = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.Member(42), sp => sp.GetRequiredService<IAccounts>().ListAsync(new AccountQuery())));
        Assert.Equal("forbidden", forbidden.Code);
    }

    [DatabaseFact]
    public async Task The_last_administrator_cannot_be_demoted_or_deactivated()
    {
        await using var own = new BizFactory();
        var first = await own.CreateAccountAsync(role: AccountRole.Admin);
        var accounts = (IServiceProvider sp) => sp.GetRequiredService<IAccounts>();
        var dto = await own.AsAsync(AccountKit.Administrator, sp => accounts(sp).GetAsync(first.AppId));

        var demoted = await Assert.ThrowsAsync<BizException>(() => own.AsAsync(AccountKit.Administrator, sp =>
            accounts(sp).SaveAsync(first.AppId, new AccountInput { Name = dto!.Name, Email = dto.Email, Role = AccountRole.User }, dto.Revision)));
        Assert.Equal(("last_admin", "Role"), (demoted.Code, demoted.Field));
        var off = await Assert.ThrowsAsync<BizException>(() => own.AsAsync(AccountKit.Administrator, sp => accounts(sp).SetActiveAsync(first.AppId, false)));
        Assert.Equal("last_admin", off.Code);

        // with a second one, the first may go
        await own.CreateAccountAsync(role: AccountRole.Admin);
        var user = await own.AsAsync(AccountKit.Administrator, sp =>
            accounts(sp).SaveAsync(first.AppId, new AccountInput { Name = dto!.Name, Email = dto.Email, Role = AccountRole.User }, dto.Revision));
        Assert.Equal(AccountRole.User, user.Role);

        // the page says it at the field
        var admin = await own.CreateAccountAsync(role: AccountRole.Admin);
        var client = await own.LoginAsync(admin.Email);
        var second = (await own.AsAsync(AccountKit.Administrator, sp => accounts(sp).ListAsync(new AccountQuery(Role: AccountRole.Admin)))).Items;
        Assert.Equal(2, second.Count);
        foreach (var other in second.Where(a => a.Id != admin.AppId))
        {
            await own.AsAsync(AccountKit.Administrator, sp => accounts(sp).SetActiveAsync(other.Id, false));
        }

        var me = await own.AsAsync(AccountKit.Administrator, sp => accounts(sp).GetAsync(admin.AppId));
        using var refused = await client.PostFormAsync("/Settings/Users/Edit?id=" + admin.AppId, new Dictionary<string, string>
        {
            ["Id"] = admin.AppId.ToString(),
            ["Name"] = me!.Name,
            ["Email"] = me.Email,
            ["Role"] = "User",
            ["IsActive"] = "true",
            ["Revision"] = me.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("Es muss mindestens ein aktiver Administrator bleiben.", await AccountKit.TextOf(refused), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Every_page_answers_for_an_administrator()
    {
        await app.EnsureAdministratorAsync();
        var company = await app.CreateCompanyAsync("Seiten " + Guid.NewGuid().ToString("N")[..6]);
        var target = await app.CreateAccountAsync(companies: company);
        await app.EnableSecondStepAsync(target);
        var admin = await app.LoginAsync((await app.CreateAccountAsync(role: AccountRole.Admin, companies: company)).Email);

        foreach (var page in AdminPages)
        {
            await admin.AssertPageAsync(page);
        }

        var edit = await admin.AssertPageAsync("/Settings/Users/Edit?id=" + target.AppId, "Person");
        Assert.Contains("Zweiten Schritt zur\u00fccksetzen", edit, StringComparison.Ordinal);
        Assert.Contains(company.AppId.ToString("D"), edit, StringComparison.Ordinal);
        Assert.Contains(target.Email, await admin.TextAsync("/Settings/Users?q=" + Uri.EscapeDataString(target.Email)), StringComparison.Ordinal);

        // the pages without the menu answer a browser that is not signed in
        await app.NewClient().AssertPageAsync("/Account/Login", "Anmelden");

        // an administrator creates an account with a password and its company; the person signs in with it
        var email = "neu-" + Guid.NewGuid().ToString("N")[..6] + "@example.test";
        using (var created = await admin.PostFormAsync("/Settings/Users/Edit", new Dictionary<string, string>
               {
                   ["Name"] = "Neue Person",
                   ["Email"] = email,
                   ["Role"] = "User",
                   ["IsActive"] = "true",
                   ["Password"] = "Geheim-2026!",
                   ["Companies"] = company.AppId.ToString("D"),
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        }

        var newcomer = await app.LoginAsync(email, "Geheim-2026!");
        Assert.Equal(company.Id, (await newcomer.GetJsonAsync<ActorSeen>(ActorProbe.Path)).CompanyId);

        // the rules of the sign-in are saved through their page
        using (var policy = await admin.PostFormAsync("/Settings/Security", new Dictionary<string, string> { ["SessionDays"] = "0", ["RequireTotp"] = "Off" }))
        {
            Assert.Contains("Zwischen 1 und 90 Tagen.", await AccountKit.TextOf(policy), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_api_maps_every_endpoint_of_the_package()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddScoped<IAccounts>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<IAccountInvitations>(_ => throw new InvalidOperationException());
        using var web = builder.Build();
        AccountsApi.Map(web.MapGroup("/api/apps/v1"));

        var routes = ((IEndpointRouteBuilder)web).DataSources
            .SelectMany(d => d.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                "GET /api/apps/v1/account",
                "GET /api/apps/v1/accounts",
                "POST /api/apps/v1/accounts",
                "POST /api/apps/v1/accounts/{id:guid}/activate",
                "POST /api/apps/v1/accounts/{id:guid}/deactivate",
                "POST /api/apps/v1/accounts/{id:guid}/invite",
                "PUT /api/apps/v1/account",
                "PUT /api/apps/v1/accounts/{id:guid}",
            ],
            routes);
    }
}
