using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Client;

/// <summary>
/// The records of one kind for <c>GET changes</c> (K-16): a module registers one per kind of record (<see cref="ChangeRecordServices.AddChangeRecords{T}"/>)
/// that answers the same DTO as its <c>GET</c>, so the client's cache holds what the module's API gives. A kind without one comes in the
/// stream without <c>record</c>; the client then asks the module.
/// </summary>
public interface IChangeRecords
{
    /// <summary>The kind of record, with the prefix of its module (<c>contacts.contact</c>), as the change log writes it.</summary>
    string RecordType { get; }

    /// <summary>The right to read it; null for every member of the company.</summary>
    string? ReadPermission { get; }

    /// <summary>
    /// What a setting of the company takes out of these records (<c>items.usePurchasePrices</c>), as a short text; null when it takes out nothing. It is
    /// part of what a cursor stands for: when it changes, the next answer starts from the beginning, for no revision tells of it.
    /// </summary>
    string? View => null;

    /// <summary>
    /// The records of <paramref name="ids"/> in the company of the actor as the module's <c>GET</c> answers them, by id. A record that is
    /// gone (or that the actor may not see) is left out: the stream then names it deleted.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct);
}

/// <summary>Registering the records of <c>GET changes</c>.</summary>
public static class ChangeRecordServices
{
    /// <summary>Registers <typeparamref name="T"/> (scoped, in the module's <c>ConfigureServices</c>).</summary>
    public static IServiceCollection AddChangeRecords<T>(this IServiceCollection services)
        where T : class, IChangeRecords
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddScoped<IChangeRecords, T>();
    }
}
