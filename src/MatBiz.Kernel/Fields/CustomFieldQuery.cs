using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using MatBiz.Contracts.Fields;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Fields;

/// <summary>A record of a module that carries custom fields: their values as a JSON object in a <c>jsonb</c> column (<see cref="ICustomFields"/>).</summary>
public interface IHasCustomValues
{
    /// <summary>The values (<c>{"industry": "logistik", "employees": 120}</c>); null without any.</summary>
    string? CustomValues { get; set; }
}

/// <summary>
/// The filters of the custom fields in the database (port of <c>CustomFieldFilters</c> of generation 2): a filter of
/// <see cref="ICustomFields.FiltersAsync"/> becomes <c>jsonb @&gt;</c> on the column of the values, so it combines with search, sorting and
/// paging. Called only in a module's <c>Business/</c> on its own queries (the toolbar comes with K-12); the column is searched nowhere else.
/// </summary>
public static class CustomFieldQuery
{
    private static readonly MethodInfo JsonContains = typeof(NpgsqlJsonDbFunctionsExtensions).GetMethods()
        .First(m => m.Name == nameof(NpgsqlJsonDbFunctionsExtensions.JsonContains) && m.GetParameters().Length == 3);

    /// <summary>
    /// <paramref name="query"/> narrowed to the records whose value of <paramref name="filter"/> is <paramref name="chosen"/>: a choice holds the key
    /// (several choices: among them), a yes/no field is <c>true</c>; "no" (<c>false</c>) also finds records without the value. Nothing chosen
    /// changes nothing.
    /// </summary>
    /// <param name="query">The module's query.</param>
    /// <param name="column">The column of the values (<c>c =&gt; c.CustomValues</c>), mapped as <c>jsonb</c>.</param>
    /// <param name="filter">The filter.</param>
    /// <param name="chosen">What was chosen (an option's value).</param>
    public static IQueryable<T> Apply<T>(IQueryable<T> query, Expression<Func<T, string?>> column, CustomFieldFilterDto filter, string? chosen)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(filter);
        if (string.IsNullOrEmpty(chosen))
        {
            return query;
        }

        if (filter.Type == CustomFieldType.Bool)
        {
            var isTrue = Contains(column, Probe(filter.Key, true));
            return chosen == "true"
                ? query.Where(isTrue)
                : query.Where(Expression.Lambda<Func<T, bool>>(Expression.Not(isTrue.Body), isTrue.Parameters));
        }

        object value = filter.Type == CustomFieldType.MultiSelect ? new[] { chosen } : chosen;
        return query.Where(Contains(column, Probe(filter.Key, value)));
    }

    /// <summary>Every filter of <paramref name="filters"/> whose name is in <paramref name="chosen"/> (<c>cf-industry</c> → <c>logistik</c>), one after the other.</summary>
    public static IQueryable<T> Apply<T>(
        IQueryable<T> query,
        Expression<Func<T, string?>> column,
        IEnumerable<CustomFieldFilterDto> filters,
        IReadOnlyDictionary<string, string?> chosen)
    {
        ArgumentNullException.ThrowIfNull(filters);
        ArgumentNullException.ThrowIfNull(chosen);
        foreach (var filter in filters)
        {
            if (chosen.TryGetValue(filter.Name, out var value))
            {
                query = Apply(query, column, filter, value);
            }
        }

        return query;
    }

    private static string Probe(string key, object value) => JsonSerializer.Serialize(new Dictionary<string, object> { [key] = value });

    /// <summary><c>x =&gt; EF.Functions.JsonContains(column(x), json) ?? false</c>: a record without values counts as "does not contain".</summary>
    private static Expression<Func<T, bool>> Contains<T>(Expression<Func<T, string?>> column, string json)
    {
        var call = Expression.Call(
            JsonContains,
            Expression.Constant(EF.Functions),
            Expression.Convert(column.Body, typeof(object)),
            Expression.Convert(Expression.Constant(json), typeof(object)));
        return Expression.Lambda<Func<T, bool>>(Expression.Coalesce(Expression.Convert(call, typeof(bool?)), Expression.Constant(false)), column.Parameters);
    }
}

/// <summary>The column of the custom values in a module's model.</summary>
public static class CustomValuesModel
{
    /// <summary>
    /// Maps <see cref="IHasCustomValues.CustomValues"/> as <c>jsonb</c>; with <paramref name="filterable"/> a GIN index (<c>jsonb_path_ops</c>),
    /// which the filters of <see cref="CustomFieldQuery"/> use.
    /// </summary>
    public static EntityTypeBuilder<T> HasCustomValues<T>(this EntityTypeBuilder<T> builder, bool filterable = true)
        where T : class, IHasCustomValues
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Property<string?>(nameof(IHasCustomValues.CustomValues)).HasColumnType("jsonb");
        if (filterable)
        {
            builder.HasIndex(nameof(IHasCustomValues.CustomValues)).HasMethod("gin").HasOperators("jsonb_path_ops");
        }

        return builder;
    }
}
