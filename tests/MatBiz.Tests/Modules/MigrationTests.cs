using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Sample.Data;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatBiz.Tests.Modules;

/// <summary>The schemas of the modules at the start.</summary>
public sealed class MigrationTests
{
    [DatabaseFact]
    public async Task Every_schema_is_migrated_in_the_order_of_requirements_also_for_a_module_that_is_off()
    {
        // beta (an extension, off in every company) requires alpha but is registered first
        await using var app = ModuleFactory.With(new BetaModule(), new GammaModule(), new AlphaModule());
        var migrator = app.Services.GetRequiredService<BizMigrator>();

        // the host's own database (K-03, schema host) belongs to no module: right after the kernel
        Assert.Equal([typeof(KernelDbContext), typeof(MatBiz.Host.Data.HostDbContext), typeof(AlphaDbContext), typeof(BetaDbContext), typeof(SampleDbContext)], migrator.Contexts.Where(t => !ProductModules.Owns(t)));
        Assert.Equal(["alpha", "beta", "gamma", "sample"], ProductModules.Without(app.Modules.All.Select(m => m.Id)));

        var company = await app.CreateCompanyAsync("Schema");
        Assert.False(app.Modules.IsOn("beta", company.Id));

        await using var connection = new NpgsqlConnection(app.Database.ConnectionString);
        await connection.OpenAsync();
        foreach (var schema in new[] { "alpha", "beta" })
        {
            await using var command = new NpgsqlCommand(
                "SELECT count(*) FROM information_schema.tables WHERE table_schema = @schema AND table_name IN ('Thing', 'OutboxMessage', '__EFMigrationsHistory')",
                connection);
            command.Parameters.AddWithValue("schema", schema);
            Assert.Equal(3L, await command.ExecuteScalarAsync());
        }

        // a second run changes nothing
        await migrator.MigrateAllAsync();
    }
}
