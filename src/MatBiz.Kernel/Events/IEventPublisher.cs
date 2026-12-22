using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Kernel.Events;

/// <summary>
/// Publishes an event of the kernel that comes with no change of its own (a sign-in, a test): it goes to <c>kernel.OutboxMessage</c> in the
/// company of <see cref="IBizHost.Actor"/> and is delivered like every other event. An event that belongs to a change is published with
/// <see cref="BizDbContext.Publish"/> before the save, in the same transaction.
/// </summary>
public interface IEventPublisher
{
    /// <summary>Stores <paramref name="payload"/> as event <paramref name="type"/> (<c>kernel.thing.happened</c>) of <paramref name="version"/>.</summary>
    /// <returns>The id of the event.</returns>
    Task<Guid> PublishAsync(string type, int version, object payload, CancellationToken ct = default);
}

/// <summary><see cref="IEventPublisher"/> through the kernel's context, in a save of its own.</summary>
internal sealed class KernelEventPublisher(KernelDbContext db) : IEventPublisher
{
    public async Task<Guid> PublishAsync(string type, int version, object payload, CancellationToken ct = default)
    {
        var before = db.ChangeTracker.Entries<OutboxMessage>().Select(e => e.Entity).ToHashSet();
        db.Publish(type, version, payload);
        var message = db.ChangeTracker.Entries<OutboxMessage>().Select(e => e.Entity).Single(m => !before.Contains(m));
        await db.SaveChangesAsync(ct);
        return message.EventId;
    }
}
