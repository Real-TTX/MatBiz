using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Automation;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Automation.Business;

/// <summary>
/// The action <c>todo</c>: a point of "Zu erledigen" with a title and a text from templates, a person and a due date in n days, about the record
/// of the event; under the key of the step (<see cref="AutomationContext.Key"/>), so the same event never makes a second point and a point somebody
/// ticked off does not come back, or under a key of its own from a template (<see cref="RuleData.TodoKey"/>), which a rule with
/// <c>todo.close</c> can close later. The point carries the right that guards the data of its event (<see cref="IEventCatalog.RightOf"/>, else
/// <c>automation.read</c>): only those with it and the person it is given to see it.
/// </summary>
public sealed class TodoAction(ITodoSink todos, IPeopleReader people, IRecordLinks links, IEventCatalog catalog, IBizHost host) : IAutomationAction
{
    public const string ActionId = "todo";

    /// <summary>The kind of its points.</summary>
    public const string Kind = "rule";

    public string Id => ActionId;

    public string Module => ModuleIds.Automation;

    public string LabelKey => "automation.Action.Todo";

    public string? HintKey => "automation.Action.Todo.Hint";

    public ActionGroup Group => ActionGroup.Act;

    public IReadOnlyList<AutomationParameter> Parameters { get; } =
    [
        new("title", "automation.Param.Title", ActionParameterKind.Template, Required: true, Max: 200),
        new("text", "automation.Param.Text", ActionParameterKind.LongTemplate, Max: 1000),
        new("assignee", "automation.Param.Assignee", ActionParameterKind.Person),
        new("dueInDays", "automation.Param.DueInDays", ActionParameterKind.Number, HintKey: "automation.Param.DueInDays.Hint", Max: 365),
        new("key", "automation.Param.Key", ActionParameterKind.Template, HintKey: "automation.Param.TodoKey.Hint", Max: 150),
    ];

    public Task<bool> IsAvailableAsync(CancellationToken ct) => Task.FromResult(true);

    public async Task<AutomationProblem?> ValidateAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (parameters.TryGetValue("assignee", out var text) && !string.IsNullOrWhiteSpace(text))
        {
            if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var person) || (await people.FindAsync([person], ct)).Count == 0)
            {
                return new AutomationProblem("assignee", "automation.Error.NoMember");
            }
        }

        return null;
    }

    public async Task<string> DescribeAsync(AutomationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (title, _, due, assignee) = await WhatAsync(context, ct);
        var language = host.Actor.Language;
        var text = Text.In(language, "automation.Describe.Todo", title);
        if (due is { } date)
        {
            text += " " + Text.In(language, "automation.Describe.Due", date.ToString("d", CultureInfo.GetCultureInfo(language == "en" ? "en-GB" : "de-DE")));
        }

        if (assignee is { } person)
        {
            text += " " + Text.In(language, "automation.Describe.For", person.Name);
        }

        return text;
    }

    public async Task<string?> ExecuteAsync(AutomationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (title, text, due, assignee) = await WhatAsync(context, ct);
        var href = context.Record is { } record ? links.HrefOf(record) : null;
        var own = context.Render("key");
        var key = own.Length == 0 ? context.Key : RuleData.TodoKey(own);
        await todos.RaiseAsync(
            new TodoSignal(key, ModuleIds.Automation, Kind, text.Length == 0 ? "automation.Todo.Rule" : "automation.Todo.RuleWithText")
            {
                Args = text.Length == 0 ? [title] : [title, text],
                Record = context.Record,
                ActionKey = href is null ? null : "automation.Todo.Open",
                ActionHref = href,
                Icon = "list-checks",
                DueDate = due,
                AssigneePersonId = assignee?.PersonId,
                Permission = catalog.RightOf(context.Envelope.Type) ?? AutomationModule.Read,
            },
            ct);

        // the protocol names the task by its title, never by its key
        return title;
    }

    private async Task<(string Title, string Text, DateOnly? Due, PersonRefDto? Assignee)> WhatAsync(AutomationContext context, CancellationToken ct)
    {
        var title = RuleData.Cut(context.Render("title"), 200)!;
        if (title.Length == 0)
        {
            title = context.RuleName;
        }

        var text = RuleData.Cut(context.Render("text"), 1000)!;
        DateOnly? due = null;
        if (int.TryParse(context.Parameter("dueInDays"), NumberStyles.None, CultureInfo.InvariantCulture, out var days) && days is >= 0 and <= 365)
        {
            var zone = TimeZoneInfo.TryFindSystemTimeZoneById(context.TimeZone, out var found) ? found : TimeZoneInfo.Utc;
            var occurred = new DateTimeOffset(DateTime.SpecifyKind(context.Envelope.OccurredUtc, DateTimeKind.Utc));
            due = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(occurred, zone).DateTime).AddDays(days);
        }

        PersonRefDto? assignee = null;
        if (long.TryParse(context.Parameter("assignee"), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            // somebody who left the company gets nothing: the point is for everybody then
            assignee = (await people.FindAsync([id], ct)).FirstOrDefault();
        }

        return (title, text, due, assignee);
    }
}

/// <summary>
/// The action <c>todo.close</c> (a state): ticks off, as a person would (<see cref="ITodoSink.CloseAsync"/>), the point a rule raised with
/// <c>todo</c> under the key the template makes from the event (<c>urlaub:{id}</c>). Only points of rules: the key is always the automation's
/// (<see cref="RuleData.TodoKey"/>), whatever the template renders to; the points of other modules are closed by those modules (E-14-security-3).
/// The first action of the kind "Status"; the states of records come from their modules through <see cref="IAutomationAction"/>.
/// </summary>
public sealed class TodoCloseAction(ITodoSink todos, IBizHost host) : IAutomationAction
{
    public const string ActionId = "todo.close";

    public string Id => ActionId;

    public string Module => ModuleIds.Automation;

    public string LabelKey => "automation.Action.TodoClose";

    public string? HintKey => "automation.Action.TodoClose.Hint";

    public ActionGroup Group => ActionGroup.Status;

    public IReadOnlyList<AutomationParameter> Parameters { get; } =
        [new("key", "automation.Param.Key", ActionParameterKind.Template, Required: true, HintKey: "automation.Param.Key.Hint", Max: 150)];

    public Task<bool> IsAvailableAsync(CancellationToken ct) => Task.FromResult(true);

    public Task<AutomationProblem?> ValidateAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken ct) => Task.FromResult<AutomationProblem?>(null);

    public Task<string> DescribeAsync(AutomationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(Text.In(host.Actor.Language, "automation.Describe.TodoClose", context.Render("key")));
    }

    public async Task<string?> ExecuteAsync(AutomationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var key = context.Render("key");
        if (key.Length == 0 || key.Contains('{', StringComparison.Ordinal))
        {
            throw new BizException("invalid", "automation.Error.KeyOpen", key);
        }

        await todos.CloseAsync(RuleData.TodoKey(key), ct);
        return null;
    }
}

/// <summary>
/// The action <c>mail</c>: a mail to a fixed address or to one the event names (<c>{email}</c>), subject and text from templates, through the
/// kernel's mail service with the key of the step as its <c>DedupKey</c> (an event that comes twice sends one mail). Without a way out it is left
/// out of the form.
/// </summary>
public sealed class MailAction(IMail mail, IBizHost host) : IAutomationAction
{
    public const string ActionId = "mail";

    public string Id => ActionId;

    public string Module => ModuleIds.Automation;

    public string LabelKey => "automation.Action.Mail";

    public string? HintKey => "automation.Action.Mail.Hint";

    public ActionGroup Group => ActionGroup.Act;

    public IReadOnlyList<AutomationParameter> Parameters { get; } =
    [
        new("to", "automation.Param.To", ActionParameterKind.Recipient, Required: true, HintKey: "automation.Param.To.Hint", Max: 500),
        new("subject", "automation.Param.Subject", ActionParameterKind.Template, Required: true, Max: 300),
        new("body", "automation.Param.Body", ActionParameterKind.LongTemplate, Required: true, Max: 5000),
    ];

    public async Task<bool> IsAvailableAsync(CancellationToken ct) => (await mail.StatusAsync(ct)).Available;

    public Task<AutomationProblem?> ValidateAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var to = parameters.GetValueOrDefault("to") ?? string.Empty;
        var addresses = to.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var bad = addresses.FirstOrDefault(a => !a.Contains('{', StringComparison.Ordinal) && !System.Net.Mail.MailAddress.TryCreate(a, out _));
        return Task.FromResult(bad is null ? null : new AutomationProblem("to", "automation.Error.BadAddress", bad));
    }

    public Task<string> DescribeAsync(AutomationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(Text.In(host.Actor.Language, "automation.Describe.Mail", context.Render("to"), context.Render("subject")));
    }

    public async Task<string?> ExecuteAsync(AutomationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var to = context.Render("to");
        if (to.Length == 0 || to.Contains('{', StringComparison.Ordinal))
        {
            throw new BizException("mail_no_recipient", "automation.Error.NoRecipient", to);
        }

        await mail.QueueAsync(
            new MailRequest(to, null, context.Render("subject"), context.Render("body"), Record: context.Record, DedupKey: context.Key, Language: context.Language),
            ct);

        // the protocol names the mail by its recipients
        return to;
    }
}

/// <summary>
/// The action <c>webhook</c>: queues the envelope of the event for an address (<c>http</c>, <c>https</c>) in the kernel's queue of webhooks
/// (<see cref="IWebhookQueue"/>): the kernel's sender posts it outside the delivery of events, signed with the action's own secret (shown once),
/// with the key of the step as <c>Idempotency-Key</c>, 10 seconds, no redirects, and tries again after 1, 5, 30 minutes, 2 and 12 hours. The
/// step is done once the call is queued; the protocol shows how the delivery stands, and a call the kernel gives up fails the step and its run
/// (<see cref="RuleDeliveries"/>). Run again by hand, the step queues the call once more. Whoever saves such a rule needs
/// <c>kernel.webhooks.manage</c>: it sends data outside.
/// </summary>
public sealed class WebhookAction(IWebhookQueue queue, IBizHost host) : IAutomationAction
{
    public const string ActionId = "webhook";

    public string Id => ActionId;

    public string Module => ModuleIds.Automation;

    public string LabelKey => "automation.Action.Webhook";

    public string? HintKey => "automation.Action.Webhook.Hint";

    public ActionGroup Group => ActionGroup.Act;

    public bool HasSecret => true;

    public IReadOnlyList<string> RequiredRights(IReadOnlyDictionary<string, string> parameters) => [KernelRights.WebhooksManage];

    public IReadOnlyList<AutomationParameter> Parameters { get; } =
        [new("url", "automation.Param.Url", ActionParameterKind.Url, Required: true, HintKey: "automation.Param.Url.Hint", Max: 2000)];

    public Task<bool> IsAvailableAsync(CancellationToken ct) => Task.FromResult(true);

    public Task<AutomationProblem?> ValidateAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var url = parameters.GetValueOrDefault("url")?.Trim();
        var ok = Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        return Task.FromResult(ok ? null : new AutomationProblem("url", "automation.Error.BadUrl"));
    }

    public Task<string> DescribeAsync(AutomationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(Text.In(host.Actor.Language, "automation.Describe.Webhook", context.Parameter("url") ?? string.Empty));
    }

    public async Task<string?> ExecuteAsync(AutomationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var url = context.Parameter("url") ?? throw new BizException("invalid", "automation.Error.BadUrl");
        var delivery = await queue.EnqueueAsync(new WebhookTarget(url, context.Secret ?? string.Empty), context.Envelope, context.Key, ModuleIds.Automation, ct);
        return delivery.ToString("D");
    }
}

/// <summary>
/// The automation's ear for the end of the calls its webhooks queued (<see cref="IWebhookOrigin"/>): a call the kernel gave up fails its step and
/// run, the rule shows the error and <c>automation.rule.failed</c> goes out (<see cref="RuleEngine.DeliveryFailedAsync"/>).
/// </summary>
/// <param name="services">The services of the sender's scope (the engine works on the module's internal context).</param>
public sealed class RuleDeliveries(IServiceProvider services) : IWebhookOrigin
{
    public string Origin => ModuleIds.Automation;

    public Task GivenUpAsync(string idempotencyKey, Guid deliveryId, WebhookDeliveryDto delivery, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        return services.GetRequiredService<RuleEngine>().DeliveryFailedAsync(idempotencyKey, deliveryId, delivery.LastError, ct);
    }
}
