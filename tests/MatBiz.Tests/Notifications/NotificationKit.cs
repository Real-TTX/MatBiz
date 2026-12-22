using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Notifications;
using MatBiz.Kernel.Rights;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Notifications;

/// <summary>What the tests of the notifications and of "Zu erledigen" share: real persons with their rights, notes of the sample, the dispatcher.</summary>
internal static class NotificationKit
{
    /// <summary>The key of a role of the company without any right (made by <see cref="CreateBareRoleAsync"/>).</summary>
    public const string BareRole = "bare";

    /// <summary>A tag that keeps the names of a test apart.</summary>
    public static string Tag() => Guid.NewGuid().ToString("N")[..6];

    /// <summary>The actor of a real person in <paramref name="company"/>, with the rights its roles give it there (K-04).</summary>
    public static Task<BizActor> ActorAsync(this BizFactory app, TestAccount person, TestCompany company) => app.AsAsync(TestActors.System(company.Id), async sp =>
    {
        var rights = await sp.GetRequiredService<IRightsResolver>().ResolveAsync(person.PersonId, company.Id, isAdmin: false);
        return TestActors.Person(company.Id) with { PersonId = person.PersonId, DisplayName = person.Email, Rights = rights };
    });

    /// <summary>A role of the company without a right (key <see cref="BareRole"/>), so a person of it may read no module.</summary>
    public static Task CreateBareRoleAsync(this BizFactory app, TestCompany company) => app.AsAsync(TestActors.Admin(company.Id), async sp =>
    {
        var role = await sp.GetRequiredService<RoleService>().SaveAsync(new RoleInput { Key = BareRole, Name = "Ohne Rechte" }, revision: null);
        await sp.GetRequiredService<RoleService>().SetRightsAsync(role.Id, [], role.Revision);
    });

    /// <summary>Saves a note of the sample as <paramref name="actor"/> (it publishes <c>sample.note.saved</c>).</summary>
    public static Task<SampleNoteDto> SaveNoteAsync(this BizFactory app, BizActor actor, string title, string body = "Text") =>
        app.AsAsync(actor, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, title, body), revision: null));

    /// <summary>
    /// Delivers every event that is due, pass after pass until none is left (events of handlers go out too; a pass takes 50 per outbox, and the
    /// shared database of the fixture holds the events of every company the other tests made, one per module that was switched on).
    /// </summary>
    public static async Task DispatchAsync(this BizFactory app)
    {
        var dispatcher = app.Services.GetRequiredService<EventDispatcher>();
        for (var pass = 0; pass < 100 && await dispatcher.DispatchOnceAsync() > 0; pass++)
        {
        }
    }

    /// <summary>The notifications service as <paramref name="actor"/>.</summary>
    public static Task<T> NotificationsAsync<T>(this BizFactory app, BizActor actor, Func<INotifications, Task<T>> action) =>
        app.AsAsync(actor, sp => action(sp.GetRequiredService<INotifications>()));
}
