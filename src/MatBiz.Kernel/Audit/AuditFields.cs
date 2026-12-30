using System.Reflection;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Audit;

/// <summary>
/// Which fields of the audit log an actor may read: a property with <see cref="AuditRightAttribute"/> only with its right, one with
/// <see cref="NoAuditAttribute"/> never (a row written before the property was marked still holds its value). Found once in the models of every
/// registered database; a field of an unknown kind of record shows.
/// </summary>
internal sealed class AuditFields(IEnumerable<BizContextType> contexts, IServiceScopeFactory scopes)
{
    private readonly Lazy<IReadOnlyDictionary<(string RecordType, string Field), string?>> _guarded = new(() => Find(contexts, scopes));

    /// <summary>Whether <paramref name="actor"/> may read <paramref name="field"/> of a <paramref name="recordType"/> in the log.</summary>
    public bool Shows(string? recordType, string field, BizActor actor) =>
        recordType is null || !_guarded.Value.TryGetValue((recordType, field), out var right) || (right is not null && actor.Has(right));

    /// <summary>Whether <paramref name="field"/> of a <paramref name="recordType"/> is guarded, and by which <paramref name="right"/>: null when nobody may read it.</summary>
    public bool IsGuarded(string? recordType, string field, out string? right)
    {
        right = null;
        return recordType is not null && _guarded.Value.TryGetValue((recordType, field), out right);
    }

    private static Dictionary<(string RecordType, string Field), string?> Find(IEnumerable<BizContextType> contexts, IServiceScopeFactory scopes)
    {
        var guarded = new Dictionary<(string RecordType, string Field), string?>();
        using var scope = scopes.CreateScope();
        foreach (var type in contexts.Select(c => c.Type).Distinct())
        {
            // the model of the context names its records and properties (nothing is read from the database)
            var context = (BizDbContext)scope.ServiceProvider.GetRequiredService(type);
            foreach (var entity in context.Model.GetEntityTypes().Where(e => typeof(BizEntity).IsAssignableFrom(e.ClrType)))
            {
                foreach (var property in entity.GetProperties().Where(p => p.PropertyInfo is not null))
                {
                    if (property.PropertyInfo!.IsDefined(typeof(NoAuditAttribute), inherit: true))
                    {
                        guarded[(context.RecordType(entity.ClrType), property.Name)] = null;
                    }
                    else if (property.PropertyInfo.GetCustomAttribute<AuditRightAttribute>(inherit: true) is { } guard)
                    {
                        guarded[(context.RecordType(entity.ClrType), property.Name)] = guard.Right;
                    }
                }
            }
        }

        return guarded;
    }
}
