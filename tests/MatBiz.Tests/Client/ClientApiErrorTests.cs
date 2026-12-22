using System.Net;
using System.Text;
using MatBiz.Contracts.Client;
using MatBiz.Tests.Support;
using MatBiz.Web.Api;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Client;

/// <summary>Every error of <c>/api/apps/v1</c> has the one form (K-16): never an HTML page, never the sign-in.</summary>
public sealed class ClientApiErrorTests
{
    [DatabaseFact]
    public async Task Every_error_is_a_problem_never_a_page()
    {
        await using var app = BizFactory.With(services => services.AddSingleton(new ClientApiLimits { CallsPerMinute = 3 }));
        var company = await app.CreateCompanyAsync("Fehler");

        // 401: no key, nothing cached
        using (var nobody = await app.NewClient().GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative)))
        {
            await nobody.ProblemAsync(HttpStatusCode.Unauthorized, ApiCodes.Unauthorized);
            Assert.Equal("Bearer", nobody.Headers.WwwAuthenticate.ToString());
            Assert.True(nobody.Headers.CacheControl?.NoStore);
        }

        // 404: a path that is not there, also below a module
        using (var nowhere = await app.ApiClient().GetAsync(new Uri(ClientKit.Api + "nowhere/at/all", UriKind.Relative)))
        {
            await nowhere.ProblemAsync(HttpStatusCode.NotFound, ApiCodes.NotFound);
        }

        var admin = app.ClientAs(TestActors.Admin(company.Id));
        using (var missing = await admin.GetAsync(new Uri(ClientKit.Api + "sample/nothing", UriKind.Relative)))
        {
            await missing.ProblemAsync(HttpStatusCode.NotFound, ApiCodes.NotFound);
        }

        // 400: a body that is no JSON
        using (var broken = await admin.PostAsync(new Uri(ClientKit.Api + "company/bank-accounts", UriKind.Relative), new StringContent("{ not json", Encoding.UTF8, "application/json")))
        {
            await broken.ProblemAsync(HttpStatusCode.BadRequest, ApiCodes.InvalidJson);
        }

        // 413: more than 4 MB
        using (var large = await admin.PostAsync(new Uri(ClientKit.Api + "company/bank-accounts", UriKind.Relative), new ByteArrayContent(new byte[(4 * 1024 * 1024) + 1])))
        {
            await large.ProblemAsync(HttpStatusCode.RequestEntityTooLarge, ApiCodes.TooLarge);
        }

        // 403 of a right, as a problem
        using (var forbidden = await app.ClientAs(TestActors.Person(company.Id)).GetAsync(new Uri(ClientKit.Api + "audit", UriKind.Relative)))
        {
            await forbidden.ProblemAsync(HttpStatusCode.Forbidden, ApiCodes.Forbidden);
        }

        // 429: per key and minute
        var key = app.Bearer("mbz_" + Guid.NewGuid().ToString("N"));
        for (var i = 0; i < 3; i++)
        {
            using var call = await key.GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative));
            Assert.Equal(HttpStatusCode.Unauthorized, call.StatusCode);
        }

        using var limited = await key.GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative));
        await limited.ProblemAsync(HttpStatusCode.TooManyRequests, ApiCodes.RateLimited);
    }

    [DatabaseFact]
    public async Task The_files_of_the_kernel_answer_in_the_group()
    {
        await using var app = new BizFactory();
        var company = await app.CreateCompanyAsync("Dateien");
        var admin = app.ClientAs(TestActors.Admin(company.Id));

        using var none = await admin.GetAsync(new Uri(ClientKit.Api + "attachments", UriKind.Relative));
        var problem = await none.ProblemAsync((HttpStatusCode)422, ApiCodes.Invalid);
        Assert.Equal("recordId", problem.GetProperty("field").GetString());

        using var unknown = await admin.GetAsync(new Uri(ClientKit.Api + "files/" + Guid.NewGuid(), UriKind.Relative));
        await unknown.ProblemAsync(HttpStatusCode.NotFound, ApiCodes.NotFound);
    }
}
