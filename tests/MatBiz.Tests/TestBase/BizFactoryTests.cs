using System.Net;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace MatBiz.Tests.TestBase;

/// <summary>The fixture itself: a database and a data folder of its own, gone afterwards, and the start it promises.</summary>
public sealed class BizFactoryTests
{
    [DatabaseFact]
    public async Task Two_fixtures_never_share_a_database_or_a_data_folder()
    {
        await using var first = new BizFactory();
        await using var second = new BizFactory();

        var a = await SeenAsync(first);
        var b = await SeenAsync(second);

        Assert.Equal(first.Database.Name, a.Database);
        Assert.Equal(second.Database.Name, b.Database);
        Assert.Equal(first.DataDirectory, a.DataDirectory);
        Assert.Equal(second.DataDirectory, b.DataDirectory);
        Assert.NotEqual(a.Database, b.Database);
        Assert.NotEqual(a.DataDirectory, b.DataDirectory);
        Assert.True(await first.Database.ExistsAsync());
        Assert.True(await second.Database.ExistsAsync());
        Assert.True(Directory.Exists(a.DataDirectory));
        Assert.True(Directory.Exists(b.DataDirectory));
    }

    [DatabaseFact]
    public async Task The_database_and_the_folder_are_gone_afterwards()
    {
        var app = new BizFactory();
        TestDb db;
        string folder;
        try
        {
            using var health = await app.NewClient().GetAsync(new Uri("/api/health", UriKind.Relative));
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            db = app.Database;
            folder = app.DataDirectory;
            Assert.True(await db.ExistsAsync());
            Assert.True(Directory.Exists(folder));
        }
        finally
        {
            await app.DisposeAsync();
        }

        Assert.False(await db.ExistsAsync());
        Assert.False(Directory.Exists(folder));
    }

    [DatabaseFact]
    public async Task The_start_is_development_with_the_sample_module_and_without_the_platform()
    {
        const string name = "MATIDENTITY_AUTHORITY";
        var before = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, "http://identity.invalid");
        string? duringStart = "not read";
        try
        {
            // the services are configured while the app starts: what the variable says there is what the app sees
            await using var app = BizFactory.With(_ => duringStart = Environment.GetEnvironmentVariable(name));
            // a person without a company: the page needs a sign-in (K-03) and its right (K-04), and no company switches the module off
            using var sample = await app.ClientAs(TestActors.Member(7_777, MatBiz.Sample.SampleModule.NotesRead)).GetAsync(new Uri("/sample", UriKind.Relative));

            Assert.True(app.Services.GetRequiredService<IHostEnvironment>().IsDevelopment());
            Assert.Equal(HttpStatusCode.OK, sample.StatusCode);
            Assert.Null(duringStart);
            Assert.Equal("http://identity.invalid", Environment.GetEnvironmentVariable(name));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, before);
        }
    }

    private static Task<(string Database, string DataDirectory)> SeenAsync(BizFactory app) => app.InScopeAsync(sp =>
    {
        var host = sp.GetRequiredService<IBizHost>();
        return Task.FromResult((new NpgsqlConnectionStringBuilder(host.ConnectionString).Database ?? string.Empty, host.DataDirectory));
    });
}
