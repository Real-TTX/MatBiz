using System.Collections;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.Internal;
using Npgsql.EntityFrameworkCore.PostgreSQL.Migrations;

namespace MatBiz.Kernel.Data;

/// <summary>One model per context and schema in the database: two hosts in one process (tests) may lay out the same context with and without a prefix.</summary>
internal sealed class BizModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) =>
        context is BizDbContext biz ? (context.GetType(), biz.DatabaseSchema, designTime) : (context.GetType(), designTime);
}

/// <summary>
/// The SQL of the migrations with the host's prefix: a migration is made without one (<c>dotnet ef</c> names the schema <c>sample</c>), so
/// before the SQL is written every schema of the context's own (<see cref="BizDbContext.Schema"/>) becomes the schema in the database
/// (<see cref="BizDbContext.DatabaseSchema"/>). Raw SQL of a migration (<c>migrationBuilder.Sql</c>) is not touched: it must not name a schema.
/// </summary>
#pragma warning disable EF1001 // Npgsql's generator takes its singleton options, a type of its "Internal" namespace
internal sealed class BizMigrationsSqlGenerator(MigrationsSqlGeneratorDependencies dependencies, INpgsqlSingletonOptions npgsqlOptions)
    : NpgsqlMigrationsSqlGenerator(dependencies, npgsqlOptions)
#pragma warning restore EF1001
{
    public override IReadOnlyList<MigrationCommand> Generate(
        IReadOnlyList<MigrationOperation> operations,
        IModel? model = null,
        MigrationsSqlGenerationOptions options = MigrationsSqlGenerationOptions.Default)
    {
        if (Dependencies.CurrentContext.Context is BizDbContext { SchemaPrefix.Length: > 0 } biz)
        {
            foreach (var operation in operations)
            {
                SchemaRewriter.Rewrite(operation, biz.Schema, biz.DatabaseSchema);
            }
        }

        return base.Generate(operations, model, options);
    }
}

/// <summary>Replaces one schema by another in a migration operation and in the operations inside it (columns, keys of a new table …).</summary>
internal static class SchemaRewriter
{
    public static void Rewrite(MigrationOperation operation, string from, string to)
    {
        foreach (var property in operation.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            if (property.PropertyType == typeof(string))
            {
                var isSchema = property.Name.EndsWith("Schema", StringComparison.Ordinal)
                               || (property.Name == nameof(EnsureSchemaOperation.Name) && operation is EnsureSchemaOperation or DropSchemaOperation);
                if (isSchema && property.CanWrite && string.Equals((string?)property.GetValue(operation), from, StringComparison.Ordinal))
                {
                    property.SetValue(operation, to);
                }
            }
            else if (typeof(MigrationOperation).IsAssignableFrom(property.PropertyType))
            {
                if (property.GetValue(operation) is MigrationOperation inner)
                {
                    Rewrite(inner, from, to);
                }
            }
            else if (property.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(property.PropertyType))
            {
                if (property.GetValue(operation) is IEnumerable items)
                {
                    foreach (var inner in items.OfType<MigrationOperation>())
                    {
                        Rewrite(inner, from, to);
                    }
                }
            }
        }
    }
}
