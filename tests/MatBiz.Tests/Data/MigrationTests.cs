using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Changes;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Sample.Business;
using MatBiz.Sample.Data;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatBiz.Tests.Data;

/// <summary>Every schema migrates on its own at the start, with its own history, also under the host's prefix.</summary>
public sealed class MigrationTests
{
    [DatabaseFact]
    public async Task Every_schema_has_its_own_history()
    {
        await using var app = new BizFactory();
        _ = app.Services;

        var tables = await TablesAsync(app.Database);
        var histories = await HistoriesAsync(app.Database, "kernel", "sample");
        await app.Services.GetRequiredService<BizMigrator>().MigrateAllAsync();

        Assert.Contains(("kernel", "__EFMigrationsHistory"), tables);
        Assert.Contains(("sample", "__EFMigrationsHistory"), tables);
        Assert.Contains(("kernel", "ChangeLog"), tables);
        Assert.Contains(("kernel", "OutboxMessage"), tables);
        Assert.Contains(("sample", "Note"), tables);
        Assert.Contains(("sample", "OutboxMessage"), tables);
        Assert.DoesNotContain(tables, t => t.Schema == "public");
        Assert.All(histories, h => Assert.NotEmpty(h.Value));
        Assert.Equal(histories, await HistoriesAsync(app.Database, "kernel", "sample"));
        Assert.Equal(tables, await TablesAsync(app.Database));
    }

    [DatabaseFact]
    public async Task No_context_has_a_change_of_its_model_without_a_migration()
    {
        // what "dotnet ef migrations has-pending-model-changes" asks, for every context of the app
        await using var app = new BizFactory();

        var pending = await app.InScopeAsync(sp => Task.FromResult(new[]
        {
            (nameof(KernelDbContext), sp.GetRequiredService<KernelDbContext>().Database.HasPendingModelChanges()),
            (nameof(SampleDbContext), sp.GetRequiredService<SampleDbContext>().Database.HasPendingModelChanges()),
        }));

        Assert.Equal([(nameof(KernelDbContext), false), (nameof(SampleDbContext), false)], pending);
    }

    [DatabaseFact]
    public async Task A_schema_prefix_moves_every_schema()
    {
        await using var plain = new BizFactory();
        await using var prefixed = BizFactory.With(services => services.AddSingleton(new BizDataOptions { SchemaPrefix = "matbiz_" }));
        var company = DataFactory.NewCompany();
        var actor = TestActors.Admin(company);

        var notes = new List<SampleNoteDto>();
        var pages = new List<int>();
        foreach (var app in new[] { plain, prefixed })
        {
            notes.Add(await app.AsAsync(actor, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "Im Schema", null), null)));
            pages.Add(await app.AsAsync(actor, async sp => (await sp.GetRequiredService<IChangeLog>().ReadAsync(company, 0, 10)).Items.Count));
        }

        var plainTables = await TablesAsync(plain.Database);
        var prefixedTables = await TablesAsync(prefixed.Database);
        Assert.Equal(["host", "kernel", "sample"], ProductModules.Without(plainTables.Select(t => t.Schema).Distinct()).Order(StringComparer.Ordinal));
        Assert.Equal(["matbiz_host", "matbiz_kernel", "matbiz_sample"], prefixedTables.Select(t => t.Schema).Distinct().Where(s => !ProductModules.Owns(s["matbiz_".Length..])).Order(StringComparer.Ordinal));
        Assert.Equal(
            plainTables.Select(t => ("matbiz_" + t.Schema, t.Table)).Order(),
            prefixedTables.Order());
        Assert.Equal([1, 1], pages);
        Assert.Equal(1L, await CountAsync(prefixed.Database, "matbiz_kernel", "ChangeLog"));
        Assert.Equal(1L, await CountAsync(prefixed.Database, "matbiz_sample", "Note"));
        Assert.Equal(1L, await CountAsync(prefixed.Database, "matbiz_sample", "OutboxMessage"));
        Assert.NotEmpty((await HistoriesAsync(prefixed.Database, "matbiz_kernel", "matbiz_sample")).SelectMany(h => h.Value));
        Assert.Equal(1L, await CountAsync(plain.Database, "kernel", "ChangeLog"));
        Assert.All(notes, n => Assert.Equal(1, n.Revision));
    }

    /// <summary>The tables of the database outside PostgreSQL's own schemas.</summary>
    private static async Task<List<(string Schema, string Table)>> TablesAsync(TestDb db)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT table_schema, table_name FROM information_schema.tables WHERE table_schema NOT IN ('pg_catalog', 'information_schema') ORDER BY 1, 2",
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        var tables = new List<(string, string)>();
        while (await reader.ReadAsync())
        {
            tables.Add((reader.GetString(0), reader.GetString(1)));
        }

        return tables;
    }

    /// <summary>The migrations in the history of every schema of <paramref name="schemas"/>.</summary>
    private static async Task<Dictionary<string, List<string>>> HistoriesAsync(TestDb db, params string[] schemas)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        var histories = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var schema in schemas)
        {
            await using var command = new NpgsqlCommand($"SELECT \"MigrationId\" FROM \"{schema}\".\"__EFMigrationsHistory\" ORDER BY 1", connection);
            await using var reader = await command.ExecuteReaderAsync();
            var ids = new List<string>();
            while (await reader.ReadAsync())
            {
                ids.Add(reader.GetString(0));
            }

            histories[schema] = ids;
        }

        return histories;
    }

    private static async Task<long> CountAsync(TestDb db, string schema, string table)
    {
        await using var connection = new NpgsqlConnection(db.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM \"{schema}\".\"{table}\"", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
