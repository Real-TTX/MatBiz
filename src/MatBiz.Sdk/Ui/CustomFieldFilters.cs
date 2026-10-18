using System.Linq.Expressions;
using System.Text.Json;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Sdk.Ui;

/// <summary>
/// Filters of a list from the custom fields of its kind of record: every choice (one or several) and every yes/no field becomes a filter of the toolbar.
/// They work in the database (<c>jsonb @&gt;</c> on the column of the values), so they combine with search, sorting and paging.
/// </summary>
public static class CustomFieldFilters
{
    /// <param name="values">The column of the custom values (<c>c =&gt; c.CustomValues</c>), mapped as <c>jsonb</c>.</param>
    public static async Task<IReadOnlyList<FilterSpec<T>>> ForAsync<T>(string recordType, Expression<Func<T, string?>> values, ICustomFields fields, ILookups lookups,
        CancellationToken ct = default)
    {
        var filters = new List<FilterSpec<T>>();
        foreach (var field in await fields.FieldsAsync(recordType, false, ct))
        {
            IReadOnlyList<FilterOption> options;
            switch (field.Type)
            {
                case CustomFieldType.Bool:
                    options = [new("true", "Ja"), new("false", "Nein")];
                    break;
                case CustomFieldType.Select or CustomFieldType.MultiSelect when field.LookupKey is not null:
                    options = [.. (await lookups.ValuesAsync(field.LookupKey, false, ct)).Select(v => new FilterOption(v.Key, v.Label))];
                    break;
                default:
                    continue;
            }

            if (options.Count == 0)
            {
                continue;
            }

            var key = field.Key;
            var type = field.Type;
            filters.Add(new FilterSpec<T>("cf-" + key, field.Label, options, (query, value) =>
            {
                // {"key": "value"}, {"key": ["value"]} for several choices, {"key": true} for yes/no; "Nein" also finds records without the value.
                object probe = type switch
                {
                    CustomFieldType.Bool => value == "true",
                    CustomFieldType.MultiSelect => new[] { value },
                    _ => value,
                };
                var json = JsonSerializer.Serialize(new Dictionary<string, object> { [key] = probe });
                var contains = Contains(values, json);
                if (type == CustomFieldType.Bool && value == "false")
                {
                    var isTrue = Contains(values, JsonSerializer.Serialize(new Dictionary<string, object> { [key] = true }));
                    return query.Where(Expression.Lambda<Func<T, bool>>(Expression.Not(isTrue.Body), isTrue.Parameters));
                }

                return query.Where(contains);
            }));
        }

        return filters;
    }

    /// <summary>The list with the filters of the custom fields added after its own.</summary>
    public static async Task<ListSpec<T>> WithCustomFieldsAsync<T>(this ListSpec<T> spec, string recordType, Expression<Func<T, string?>> values, ICustomFields fields,
        ILookups lookups, CancellationToken ct = default)
        => spec with { Filters = [.. spec.Filters, .. await ForAsync(recordType, values, fields, lookups, ct)] };

    /// <summary><c>x =&gt; EF.Functions.JsonContains(values(x), json)</c></summary>
    private static Expression<Func<T, bool>> Contains<T>(Expression<Func<T, string?>> values, string json)
    {
        var method = typeof(NpgsqlJsonDbFunctionsExtensions).GetMethods()
            .First(m => m.Name == nameof(NpgsqlJsonDbFunctionsExtensions.JsonContains) && m.GetParameters().Length == 3);
        var call = Expression.Call(method, Expression.Constant(EF.Functions), Expression.Convert(values.Body, typeof(object)),
            Expression.Convert(Expression.Constant(json), typeof(object)));
        return Expression.Lambda<Func<T, bool>>(Expression.Coalesce(Expression.Convert(call, typeof(bool?)), Expression.Constant(false)), values.Parameters);
    }
}
