using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Tasks;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Tasks;
using MatBiz.Kernel.Todos;
using MatBiz.Tests.Notifications;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Tasks;

/// <summary>The test classes of the tasks in MatDo (C-08): one app with a clock of its own, a <see cref="FakeMatDo"/> per test.</summary>
[CollectionDefinition(Name)]
public sealed class TaskCollection : ICollectionFixture<BizFactory>
{
    public const string Name = "matdo";
}

/// <summary>A company with a real administrator who connects it.</summary>
internal sealed record TaskOffice(BizFactory App, TestCompany Company, BizActor Admin)
{
    public Task<T> TasksAsync<T>(Func<TaskBoardService, Task<T>> action) => App.AsAsync(Admin, sp => action(sp.GetRequiredService<TaskBoardService>()));

    public Task TasksAsync(Func<TaskBoardService, Task> action) => App.AsAsync(Admin, sp => action(sp.GetRequiredService<TaskBoardService>()));

    public Task<TaskBoardStatusDto> StatusAsync() => TasksAsync(t => t.StatusAsync());

    /// <summary>Signs in at <paramref name="matDo"/> as a person does: address, code, "Erlauben".</summary>
    public async Task ConnectAsync(FakeMatDo matDo)
    {
        await TasksAsync(t => t.StartConnectAsync(matDo.Address));
        matDo.Decide(allow: true);
        await TasksAsync(t => t.PollAsync());
    }

    /// <summary>Delivers every event that waits.</summary>
    public Task DispatchAsync() => App.DispatchAsync();

    /// <summary>What the worker does for the company.</summary>
    public Task<int> SendAsync() => App.AsAsync(TestActors.System(Company.Id), sp => sp.GetRequiredService<TaskBoardService>().RunDueAsync());

    /// <summary>Events, then the worker.</summary>
    public async Task<int> WorkAsync()
    {
        await DispatchAsync();
        return await SendAsync();
    }

    public Task SinkAsync(Func<ITodoSink, Task> action) => App.AsAsync(TestActors.System(Company.Id), sp => action(sp.GetRequiredService<ITodoSink>()));

    public Task RaiseAsync(TodoSignal signal) => SinkAsync(s => s.RaiseAsync(signal));

    public Task<T> TodosAsync<T>(BizActor actor, Func<ITodos, Task<T>> action) => App.AsAsync(actor, sp => action(sp.GetRequiredService<ITodos>()));

    public Task<T> TodosAsync<T>(Func<ITodos, Task<T>> action) => TodosAsync(Admin, action);

    public async Task<List<TodoDto>> OpenAsync() => [.. (await TodosAsync(t => t.ListAsync(new TodoQuery(PageSize: 500)))).Items];
}

internal static class TaskKit
{
    public const string Page = "/Settings/Connections/MatDo";

    public const string PublicUrl = "https://biz.example.test";

    private static readonly Dictionary<string, string> Nothing = [];

    public static async Task<TaskOffice> OfficeAsync(this BizFactory app, string name = "Aufgaben")
    {
        var company = await app.CreateCompanyAsync(name + " " + NotificationKit.Tag());
        var account = await app.CreateAccountAsync(role: AccountRole.Admin);
        await app.PublicUrlAsync(PublicUrl);
        return new TaskOffice(app, company, TestActors.Admin(company.Id) with { PersonId = account.PersonId, DisplayName = account.Email });
    }

    /// <summary>A company that is connected with <paramref name="matDo"/>.</summary>
    public static async Task<TaskOffice> OfficeAsync(this BizFactory app, FakeMatDo matDo)
    {
        var office = await app.OfficeAsync();
        await office.ConnectAsync(matDo);
        return office;
    }

    public static Task PublicUrlAsync(this BizFactory app, string? url) => app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<SettingsService>().SaveAsync(
        "kernel", SettingScope.Global, new SettingsInput(new Dictionary<string, string?> { [KernelSettings.PublicUrl] = url ?? string.Empty })));

    public static string Key() => "sample.note.check:" + Guid.NewGuid().ToString("N");

    /// <summary>A point of the sample module.</summary>
    public static TodoSignal Signal(string key, string title = "Einkauf") => new(key, ModuleIds.Sample, "note.check", "sample.Todo.Empty")
    {
        Args = [title],
        Record = new RecordRef("sample.note", Guid.CreateVersion7()),
        ActionKey = "sample.Todo.Fill",
        ActionHref = "/sample/Edit?id=4711",
        Severity = TodoSeverity.Warn,
        DueDate = new DateOnly(2026, 6, 20),
    };

    /// <summary>Presses a button of the page.</summary>
    public static async Task<string> PressAsync(this HttpClient client, string handler, Dictionary<string, string>? fields = null)
    {
        using var answer = await client.PostFormAsync(Page, fields ?? Nothing, Page + "?handler=" + handler);
        return System.Net.WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync());
    }

    public static async Task<string> CodeAsync(Func<Task> action) => (await Assert.ThrowsAnyAsync<BizException>(action)).Code;
}
