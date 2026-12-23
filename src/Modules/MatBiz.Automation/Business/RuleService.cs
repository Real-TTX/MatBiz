using System.Globalization;
using System.Text.Json;
using MatBiz.Automation.Data;
using MatBiz.Automation.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Domain.Automation;
using MatBiz.Domain.Events;
using MatBiz.Kernel.Automation;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Automation.Business;

/// <summary>
/// The rules of the company (port of generation 2's <c>TaskService</c> for rules): list, read, save with every check, switch on and off,
/// delete, the triggers and actions to choose from, and the dry run that works a rule out against the sample of its event or a real one without
/// doing anything. Reading needs <see cref="AutomationModule.Read"/>, every change <see cref="AutomationModule.Manage"/>. A rule runs as the
/// system later, so whoever saves or switches it on must be allowed what it does: read the events of its trigger (the module's right and the
/// right of its kind of record, <see cref="IEventCatalog.MayRead"/>) and hold the rights of its actions (a webhook:
/// <c>kernel.webhooks.manage</c>). The dry run and the recent events show only events the person may read. The events of the points of
/// "Zu erledigen" (<c>kernel.todo.*</c>) are no triggers. Switching a rule off, deleting it or changing the address of one of its webhooks ends
/// the calls it queued that still wait.
/// </summary>
public sealed class RuleService
{
    /// <summary>The most conditions of a rule.</summary>
    public const int MaxConditions = 10;

    /// <summary>The most actions of a rule.</summary>
    public const int MaxActions = 5;

    /// <summary>The longest name of a field and the longest value of a condition.</summary>
    public const int FieldLength = 100;

    /// <inheritdoc cref="FieldLength"/>
    public const int ValueLength = 500;

    private readonly IBizHost _host;
    private readonly AutomationDbContext _db;
    private readonly RuleEngine _engine;
    private readonly IEventCatalog _catalog;
    private readonly ISecretProtector _protector;
    private readonly ICompanyReader _companies;
    private readonly ITodoSink _todos;
    private readonly IWebhookQueue _webhooks;

    // the context is internal, so the constructor is too: the module registers a factory
    internal RuleService(
        IBizHost host, AutomationDbContext db, RuleEngine engine, IEventCatalog catalog, ISecretProtector protector, ICompanyReader companies, ITodoSink todos, IWebhookQueue webhooks)
    {
        _webhooks = webhooks;
        _host = host;
        _db = db;
        _engine = engine;
        _catalog = catalog;
        _protector = protector;
        _companies = companies;
        _todos = todos;
    }

    /// <summary>A page of the rules of the company by name.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<RuleDto>> ListAsync(RuleQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        _host.Actor.Demand(AutomationModule.Read);
        var page = new PageQuery(query.Page, query.PageSize).Normalized();
        if (_host.Actor.CompanyId is null)
        {
            return new PageResult<RuleDto>([], 0, 0, 1, page.PageSize);
        }

        var all = _db.Rule.AsNoTracking();
        var total = await all.CountAsync(ct);
        var rows = all;
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var like = SqlLike.Contains(query.Search.Trim());
            rows = rows.Where(r => EF.Functions.ILike(r.Name, like, SqlLike.Escape) || EF.Functions.ILike(r.EventType, like, SqlLike.Escape));
        }

        if (query.Active is { } active)
        {
            rows = rows.Where(r => r.IsActive == active);
        }

        var matching = await rows.CountAsync(ct);
        var items = await rows.OrderBy(r => r.Name).ThenBy(r => r.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var labels = EventLabels();
        return new PageResult<RuleDto>([.. items.Select(r => ToDto(r, labels))], total, matching, page.Page, page.PageSize);
    }

    /// <summary>One rule of the company; null when there is none (or it is deleted).</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<RuleDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Read);
        if (_host.Actor.CompanyId is null)
        {
            return null;
        }

        var rule = await _db.Rule.AsNoTracking().FirstOrDefaultAsync(r => r.AppId == id, ct);
        return rule is null ? null : ToDto(rule, EventLabels());
    }

    /// <summary>
    /// Creates a rule (<see cref="RuleInput.Id"/> null or an id that is new: the client's choice) or changes one, after every check. A new
    /// webhook gets its secret here, in the answer of this save only; a webhook that stays keeps its secret. A rule that becomes active (or gets
    /// another trigger while active) handles the events from now on; saving it as active ends a pause.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c> (also: the trigger or an action needs a right the person lacks), <c>no_company</c>, <c>conflict</c>, <c>not_found</c> (a
    /// rule that was deleted); at the field: <c>required</c>, <c>too_long</c>, <c>too_many</c>, <c>invalid_trigger</c>, <c>invalid</c>.
    /// </exception>
    public async Task<RuleSavedDto> SaveAsync(RuleInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _host.Actor.Demand(AutomationModule.Manage);
        RequireCompany();
        var (name, type, conditions, actions) = await CheckAsync(input, ct);

        var rule = input.Id is { } id ? await _db.Rule.FirstOrDefaultAsync(r => r.AppId == id, ct) : null;
        var wasPaused = false;
        var wasActive = false;
        if (rule is null)
        {
            // a rule that somebody deleted meanwhile (its id stays taken) is gone, not new
            if (input.Id is { } chosen && chosen != Guid.Empty
                && (input.Revision is not null || await _db.Rule.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(r => r.AppId == chosen, ct)))
            {
                throw new BizException("not_found", "automation.Error.NotFound");
            }

            rule = new Rule { AppId = input.Id is { } given && given != Guid.Empty ? given : Guid.CreateVersion7() };
            _db.Rule.Add(rule);
        }
        else
        {
            _db.ExpectRevision(rule, input.Revision);
            wasPaused = rule.PausedReason is not null;
            wasActive = rule.IsActive;
        }

        var oldActions = RuleData.Actions(rule);
        var oldSecrets = RuleData.Secrets(rule, _protector);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var stored = new List<ActionDto>();
        var secrets = new Dictionary<string, string>(StringComparer.Ordinal);
        var made = new List<RuleSecretDto>();
        for (var i = 0; i < actions.Count; i++)
        {
            var (action, parameters, wantedKey) = actions[i];
            var key = wantedKey is { Length: > 0 } k && oldActions.Any(a => a.Key == k && a.Id == action.Id) && keys.Add(k) ? k : NewKey(keys);
            stored.Add(new ActionDto(action.Id, parameters, key));
            if (action.HasSecret)
            {
                if (oldSecrets.TryGetValue(key, out var secret))
                {
                    secrets[key] = secret;
                }
                else
                {
                    secrets[key] = WebhookSignature.NewSecret();
                    made.Add(new RuleSecretDto(i + 1, key, secrets[key]));
                }
            }
        }

        // a webhook whose address changed or that went: its calls that still wait do not go out to the old address
        var hooksBefore = Hooks(oldActions);
        var hooksGone = hooksBefore.Except(Hooks(stored)).Any();
        var otherTrigger = !string.Equals(rule.EventType, type, StringComparison.Ordinal);
        rule.Name = name;
        rule.EventType = type;
        rule.IsActive = input.IsActive;
        if (input.IsActive)
        {
            rule.PausedReason = null;
            if (!wasActive || otherTrigger)
            {
                rule.ActiveSince = _host.Clock.GetUtcNow().UtcDateTime;
            }
        }
        else
        {
            rule.ActiveSince = null;
        }

        RuleData.Write(rule, conditions, stored, secrets, _protector);
        await _db.SaveChangesAsync(ct);
        if (wasPaused && input.IsActive)
        {
            await _todos.ResolveAsync(RuleEngine.PausedKey(rule.AppId), ct);
        }

        if (hooksBefore.Count > 0 && (!input.IsActive || hooksGone))
        {
            await CancelCallsAsync(rule, ct);
        }

        return new RuleSavedDto(ToDto(rule, EventLabels()), made);
    }

    /// <summary>
    /// Switches a rule on (which ends a pause and starts a new count of the brake; it handles the events from now on) or off. Switching on needs
    /// what saving needs: the right to read its trigger and the rights of its actions.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<RuleDto> SetActiveAsync(Guid id, bool active, CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Manage);
        var rule = await FindRuleAsync(id, ct);
        if (active)
        {
            DemandTrigger(rule.EventType);
            foreach (var definition in RuleData.Actions(rule))
            {
                if (_engine.Action(definition.Id) is { } action)
                {
                    DemandRights(action, definition.Parameters, null);
                }
            }
        }

        var wasPaused = rule.PausedReason is not null;
        var wasActive = rule.IsActive;
        rule.IsActive = active;
        if (active)
        {
            rule.PausedReason = null;
            if (!wasActive)
            {
                rule.ActiveSince = _host.Clock.GetUtcNow().UtcDateTime;
            }
        }
        else
        {
            rule.ActiveSince = null;
        }

        await _db.SaveChangesAsync(ct);
        if (wasPaused && active)
        {
            await _todos.ResolveAsync(RuleEngine.PausedKey(rule.AppId), ct);
        }

        if (!active)
        {
            await CancelCallsAsync(rule, ct);
        }

        return ToDto(rule, EventLabels());
    }

    /// <summary>
    /// Deletes a rule (softly: its runs stay in the protocol, but the events they kept are removed at once); a point about its pause is closed.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Manage);
        var rule = await FindRuleAsync(id, ct);
        _db.ExpectRevision(rule, revision);
        var wasPaused = rule.PausedReason is not null;
        rule.IsActive = false;
        rule.ActiveSince = null;
        _db.Rule.Remove(rule);
        await _db.SaveChangesAsync(ct);

        // nobody can run them again: the data of their events (names, amounts) and their secrets go now, also from the calls that still wait
        await _db.RuleRun.Where(r => r.RuleId == rule.Id).ExecuteUpdateAsync(s => s.SetProperty(r => r.Envelope, (string?)null).SetProperty(r => r.SecretsProtected, (string?)null), ct);
        await CancelCallsAsync(rule, ct);
        if (wasPaused)
        {
            await _todos.ResolveAsync(RuleEngine.PausedKey(rule.AppId), ct);
        }
    }

    /// <summary>
    /// The events a rule can wait for: those of the kernel and of the modules that are on in the company (newest version) that the person may
    /// read, never those of the automation; with their fields in words (<c>type</c> first) and a sample.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public Task<IReadOnlyList<TriggerDto>> TriggersAsync(CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Read);
        var language = _host.Actor.Language;
        IReadOnlyList<TriggerDto> triggers =
        [
            .. _catalog.Describe()
                .Where(c => c.ModuleId != ModuleIds.Automation && RuleData.IsTrigger(c.Type))
                .GroupBy(c => c.Type, StringComparer.Ordinal)
                .Select(g => g.MaxBy(c => c.Version)!)
                .Where(c => _catalog.MayRead(c.Type))
                .Select(c => new TriggerDto(
                    c.Type,
                    c.ModuleId,
                    ModuleName(c.ModuleId, language),
                    Text.In(language, c.DescriptionKey),
                    [
                        Field(RuleFields.TypeField, "string", false, language),
                        .. c.Fields
                            .Where(f => !string.Equals(f.Name, RuleFields.TypeField, StringComparison.OrdinalIgnoreCase))
                            .Select(f => Field(f.Name, f.Type, f.Nullable, language)),
                    ],
                    _catalog.Sample(c.Type)))
                .OrderBy(t => t.ModuleName, StringComparer.CurrentCulture)
                .ThenBy(t => t.Type, StringComparer.Ordinal),
        ];
        return Task.FromResult(triggers);
    }

    /// <summary>The rules to start from (<see cref="RuleTemplates"/>) whose event is there in the company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<RuleTemplateDto>> TemplatesAsync(CancellationToken ct = default)
    {
        var triggers = (await TriggersAsync(ct)).Select(t => t.Type).ToHashSet(StringComparer.Ordinal);
        return [.. RuleTemplates.All(_host.Actor.Language).Where(t => triggers.Contains(t.Rule.EventType ?? string.Empty))];
    }

    /// <summary>
    /// The actions a rule can take (those of the modules that are on), with whether each can run now and the person may use it (a webhook needs
    /// <c>kernel.webhooks.manage</c>).
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<ActionDefinitionDto>> ActionsAsync(CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Read);
        var language = _host.Actor.Language;
        var actor = _host.Actor;
        var list = new List<ActionDefinitionDto>();
        foreach (var action in _engine.Actions().OrderBy(a => a.Group).ThenBy(a => a.Module == ModuleIds.Automation ? 0 : 1))
        {
            var allowed = action.RequiredRights(new Dictionary<string, string>()).All(actor.Has);
            list.Add(new ActionDefinitionDto(
                action.Id,
                action.Module,
                Text.In(language, action.LabelKey),
                action.HintKey is { } hint ? Text.In(language, hint) : null,
                action.Group,
                [.. action.Parameters.Select(p => new ActionParameterDto(p.Name, Text.In(language, p.LabelKey), p.Kind, p.Required, p.HintKey is { } h ? Text.In(language, h) : null, p.Max))],
                allowed && await action.IsAvailableAsync(ct)));
        }

        return list;
    }

    /// <summary>
    /// Works <paramref name="input"/> out against the event <paramref name="eventId"/> (one the rules of the company ran for) or, without one,
    /// against the sample of the catalogue: the fields, each condition and what each action would do. Saves nothing, runs nothing.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c> (also an event the person may not read), <c>no_company</c>, <c>invalid_trigger</c>, <c>not_found</c> (an event that is gone),
    /// <c>too_many</c>, <c>invalid</c>.
    /// </exception>
    public async Task<DryRunDto> DryRunAsync(RuleInput input, Guid? eventId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _host.Actor.Demand(AutomationModule.Read);
        RequireCompany();
        input = CheckShape(input);
        var type = input.EventType?.Trim() ?? string.Empty;
        DemandTrigger(type);
        var trigger = (await TriggersAsync(ct)).FirstOrDefault(t => t.Type == type)
                      ?? throw new BizException("invalid_trigger", "automation.Error.Trigger") { Field = nameof(RuleInput.EventType) };

        var company = await _companies.CurrentAsync(ct);
        EventEnvelope envelope;
        if (eventId is { } real)
        {
            var json = await _db.RuleRun.AsNoTracking().Where(r => r.EventId == real && r.EventType == type && r.Envelope != null).Select(r => r.Envelope).FirstOrDefaultAsync(ct)
                       ?? throw new BizException("not_found", "automation.Error.EventGone");
            envelope = EventEnvelope.FromJson(json);
        }
        else
        {
            using var sample = JsonDocument.Parse(_catalog.Sample(type) ?? "{}");
            var definition = _catalog.Events.Where(e => e.Type == type).MaxBy(e => e.Version);
            envelope = new EventEnvelope(
                Guid.Empty, type, definition?.Version ?? 1, _host.Clock.GetUtcNow().UtcDateTime, company.Id, null, definition?.ModuleId ?? string.Empty, null,
                sample.RootElement.Clone());
        }

        var fields = RuleFields.Of(envelope.Type, envelope.Data, company.Language);
        var conditions = input.Conditions
            .Select(c =>
            {
                var condition = new RuleCondition(c.Field ?? string.Empty, c.Operator, c.Value);
                return new DryRunConditionDto(
                    c.Field ?? string.Empty, c.Operator, c.Value, fields.Field(c.Field ?? string.Empty)?.Text, condition.Matches(fields), FieldLabel(trigger, c.Field));
            })
            .ToList();
        var steps = await _engine.DescribeAsync(input.Id ?? Guid.Empty, input.Name?.Trim() ?? string.Empty, input.Actions, envelope, fields, company, ct);
        return new DryRunDto(
            type,
            eventId,
            eventId is null ? null : RuleData.Utc(envelope.OccurredUtc),
            fields.ToDictionary(f => f.Key, f => f.Value, StringComparer.OrdinalIgnoreCase),
            conditions.All(c => c.Matches),
            conditions,
            steps);
    }

    /// <summary>
    /// The last real events of <paramref name="eventType"/> the rules of the company ran for, newest first (for the dry run); none when the person
    /// may not read them.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<RecentEventDto>> RecentEventsAsync(string eventType, int take = 10, CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Read);
        if (_host.Actor.CompanyId is null || !RuleData.IsTrigger(eventType) || string.IsNullOrWhiteSpace(eventType) || !_catalog.MayRead(eventType))
        {
            return [];
        }

        var rows = await _db.RuleRun.AsNoTracking()
            .Where(r => r.EventType == eventType && r.Envelope != null)
            .OrderByDescending(r => r.StartedDate).ThenByDescending(r => r.Id)
            .Take(take * 5)
            .Select(r => new { r.EventId, r.Envelope })
            .ToListAsync(ct);
        var recent = new List<RecentEventDto>();
        foreach (var row in rows.DistinctBy(r => r.EventId).Take(Math.Clamp(take, 1, 50)))
        {
            var envelope = EventEnvelope.FromJson(row.Envelope!);
            var fields = RuleFields.Of(envelope.Type, envelope.Data, _host.Actor.Language);
            var summary = fields.Field("name")?.Text ?? fields.Field("title")?.Text ?? fields.Field("number")?.Text ?? string.Empty;
            recent.Add(new RecentEventDto(row.EventId, RuleData.Utc(envelope.OccurredUtc), summary));
        }

        return recent;
    }

    /// <summary>The label of the field <paramref name="name"/> of <paramref name="trigger"/>; its name when it has none.</summary>
    public static string FieldLabel(TriggerDto? trigger, string? name) =>
        trigger?.Fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))?.Label ?? name ?? string.Empty;

    /// <summary>The event of <paramref name="type"/> in words, module and description; its type when its module is off.</summary>
    internal string EventLabel(string type) => EventLabels().GetValueOrDefault(type) ?? type;

    /// <summary>A field of a payload with its label (<c>automation.FieldName.&lt;name&gt;</c>, else the name).</summary>
    private static TriggerFieldDto Field(string name, string type, bool nullable, string language) =>
        new(name, TextCatalog.Find("automation.FieldName." + name, language) ?? name, type, nullable, type is not ("array" or "object"));

    /// <summary>The checked parts of a rule: name, trigger, conditions and actions with their declared parameters only.</summary>
    private async Task<(string Name, string Type, List<ConditionDto> Conditions, List<(IAutomationAction Action, Dictionary<string, string> Parameters, string? Key)> Actions)> CheckAsync(
        RuleInput input, CancellationToken ct)
    {
        input = CheckShape(input);
        var name = input.Name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new BizException("required", "automation.Error.NameRequired") { Field = nameof(RuleInput.Name) };
        }

        if (name.Length > Rule.NameLength)
        {
            throw new BizException("too_long", "automation.Error.TooLong", Rule.NameLength) { Field = nameof(RuleInput.Name) };
        }

        var type = input.EventType?.Trim() ?? string.Empty;
        DemandTrigger(type);
        var trigger = (await TriggersAsync(ct)).FirstOrDefault(t => t.Type == type)
                      ?? throw new BizException("invalid_trigger", "automation.Error.Trigger") { Field = nameof(RuleInput.EventType) };
        var language = (await _companies.CurrentAsync(ct)).Language;

        var conditions = new List<ConditionDto>();
        for (var i = 0; i < input.Conditions.Count; i++)
        {
            var c = input.Conditions[i];
            var at = $"{nameof(RuleInput.Conditions)}[{i}]";
            var field = c.Field?.Trim() ?? string.Empty;
            if (field.Length == 0)
            {
                throw new BizException("required", "automation.Error.FieldRequired") { Field = at + ".Field" };
            }

            if (field.Length > FieldLength)
            {
                throw new BizException("too_long", "automation.Error.TooLong", FieldLength) { Field = at + ".Field" };
            }

            if (!Enum.IsDefined(c.Operator))
            {
                throw new BizException("invalid", "automation.Error.Operator") { Field = at + ".Operator" };
            }

            var value = RuleCondition.NeedsValue(c.Operator) ? c.Value?.Trim() ?? string.Empty : null;
            if (value is { Length: 0 } && c.Operator != ConditionOperator.Equals && c.Operator != ConditionOperator.NotEquals)
            {
                throw new BizException("required", "automation.Error.ValueRequired") { Field = at + ".Value" };
            }

            if (value is { Length: > ValueLength })
            {
                throw new BizException("too_long", "automation.Error.TooLong", ValueLength) { Field = at + ".Value" };
            }

            // a numeric field compares with numbers only, written as the company writes them (1.500 in German)
            if (value is { Length: > 0 } && c.Operator != ConditionOperator.Contains
                && trigger.Fields.FirstOrDefault(f => string.Equals(f.Name, field, StringComparison.OrdinalIgnoreCase))?.Type is "number" or "integer"
                && RuleCondition.ParseNumber(value, language) is null)
            {
                throw new BizException("invalid", "automation.Error.NotANumber") { Field = at + ".Value" };
            }

            conditions.Add(new ConditionDto(field, c.Operator, value));
        }

        if (input.Actions.Count == 0)
        {
            throw new BizException("required", "automation.Error.NoAction") { Field = nameof(RuleInput.Actions) };
        }

        var simple = trigger.Fields.Where(f => f.Simple).Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var actions = new List<(IAutomationAction, Dictionary<string, string>, string?)>();
        for (var i = 0; i < input.Actions.Count; i++)
        {
            var at = $"{nameof(RuleInput.Actions)}[{i}]";
            var a = input.Actions[i];
            var action = _engine.Action(a.Id)
                         ?? throw new BizException("invalid", "automation.Error.ActionUnknown", a.Id ?? string.Empty) { Field = at + ".Id" };
            var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in action.Parameters)
            {
                var value = (a.Parameters ?? new Dictionary<string, string>()).FirstOrDefault(x => string.Equals(x.Key, p.Name, StringComparison.OrdinalIgnoreCase)).Value?.Trim() ?? string.Empty;
                var paramAt = at + "." + p.Name;
                if (value.Length == 0)
                {
                    if (p.Required)
                    {
                        throw new BizException("required", "automation.Error.ParamRequired", Text.In(_host.Actor.Language, p.LabelKey)) { Field = paramAt };
                    }

                    continue;
                }

                if (p.Kind == ActionParameterKind.Number)
                {
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number > (p.Max ?? int.MaxValue))
                    {
                        throw new BizException("invalid", "automation.Error.Number", p.Max ?? int.MaxValue) { Field = paramAt };
                    }
                }
                else if (p.Max is { } max && value.Length > max)
                {
                    throw new BizException("too_long", "automation.Error.TooLong", max) { Field = paramAt };
                }

                // a recipient may name only fields the event has ({email} where no event carries one is a mistake)
                if (p.Kind == ActionParameterKind.Recipient && RuleTemplate.Placeholders(value).FirstOrDefault(f => !simple.Contains(f)) is { } unknown)
                {
                    throw new BizException("invalid", "automation.Error.UnknownField", unknown) { Field = paramAt };
                }

                parameters[p.Name] = value;
            }

            if (await action.ValidateAsync(parameters, ct) is { } problem)
            {
                throw new BizException("invalid", problem.TextKey, problem.Args) { Field = at + "." + problem.Parameter };
            }

            DemandRights(action, parameters, at + ".Id");
            actions.Add((action, parameters, a.Key));
        }

        return (name, type, conditions, actions);
    }

    /// <summary>
    /// The limits of a rule and no empty entries, before anything else looks at it (also for the dry run); the rule with empty lists for
    /// missing ones and empty parameters for missing ones.
    /// </summary>
    private static RuleInput CheckShape(RuleInput input)
    {
        var conditions = input.Conditions ?? [];
        var actions = input.Actions ?? [];
        if (conditions.Count > MaxConditions)
        {
            throw new BizException("too_many", "automation.Error.TooManyConditions", MaxConditions) { Field = nameof(RuleInput.Conditions) };
        }

        if (actions.Count > MaxActions)
        {
            throw new BizException("too_many", "automation.Error.TooManyActions", MaxActions) { Field = nameof(RuleInput.Actions) };
        }

        for (var i = 0; i < conditions.Count; i++)
        {
            if (conditions[i] is null)
            {
                throw new BizException("invalid", "automation.Error.Empty") { Field = $"{nameof(RuleInput.Conditions)}[{i}]" };
            }
        }

        for (var i = 0; i < actions.Count; i++)
        {
            if (actions[i] is not { Id.Length: > 0 })
            {
                throw new BizException("invalid", "automation.Error.Empty") { Field = $"{nameof(RuleInput.Actions)}[{i}]" };
            }
        }

        return input with
        {
            Conditions = conditions,
            Actions = [.. actions.Select(a => a with { Parameters = a.Parameters ?? new Dictionary<string, string>() })],
        };
    }

    /// <summary>
    /// Stops a trigger the person may not read: known in the company (the module is on) but behind a right the person lacks; and the events of
    /// the points of "Zu erledigen", which are no triggers (<c>invalid_trigger</c>). Another type that is no trigger is left to the caller.
    /// </summary>
    private void DemandTrigger(string type)
    {
        if (!RuleData.IsTrigger(type))
        {
            throw new BizException("invalid_trigger", "automation.Error.Trigger") { Field = nameof(RuleInput.EventType) };
        }

        if (_catalog.Events.Any(e => e.Type == type) && !_catalog.MayRead(type))
        {
            throw new BizException(BizActor.ForbiddenCode, "automation.Error.TriggerForbidden") { Field = nameof(RuleInput.EventType) };
        }
    }

    /// <summary>The webhooks of <paramref name="actions"/>: key and address.</summary>
    private static HashSet<string> Hooks(IEnumerable<ActionDto> actions) =>
        [.. actions.Where(a => a.Id == WebhookAction.ActionId).Select(a => a.Key + " " + a.Parameters?.GetValueOrDefault("url"))];

    /// <summary>Ends the calls of <paramref name="rule"/> that wait in the kernel's queue of webhooks, with their envelope and secret (E-14-recheck-2).</summary>
    private Task<int> CancelCallsAsync(Rule rule, CancellationToken ct) =>
        _webhooks.CancelAsync(ModuleIds.Automation, RuleData.StepKeyPrefix(rule.AppId), Text.In(_host.Actor.Language, "automation.Delivery.Cancelled"), ct);

    /// <summary>Stops an action the person may not give to a rule (the rule runs as the system later).</summary>
    private void DemandRights(IAutomationAction action, IReadOnlyDictionary<string, string> parameters, string? field)
    {
        var actor = _host.Actor;
        if (action.RequiredRights(parameters).FirstOrDefault(r => !actor.Has(r)) is not null)
        {
            throw new BizException(BizActor.ForbiddenCode, "automation.Error.ActionForbidden", Text.In(actor.Language, action.LabelKey)) { Field = field };
        }
    }

    private static string NewKey(HashSet<string> taken)
    {
        string key;
        do
        {
            key = RuleData.NewKey();
        }
        while (!taken.Add(key));

        return key;
    }

    private async Task<Rule> FindRuleAsync(Guid id, CancellationToken ct)
    {
        RequireCompany();
        return await _db.Rule.FirstOrDefaultAsync(r => r.AppId == id, ct) ?? throw new BizException("not_found", "automation.Error.NotFound");
    }

    private void RequireCompany()
    {
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }
    }

    /// <summary>The events of the modules that are on in words, module and description, by type.</summary>
    private Dictionary<string, string> EventLabels()
    {
        var language = _host.Actor.Language;
        return _catalog.Events
            .GroupBy(e => e.Type, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => ModuleName(g.First().ModuleId, language) + ": " + Text.In(language, g.MaxBy(e => e.Version)!.DescriptionKey),
                StringComparer.Ordinal);
    }

    private static string ModuleName(string module, string language) =>
        TextCatalog.Find(module + ".Module.Name", language) ?? module;

    private static RuleDto ToDto(Rule rule, IReadOnlyDictionary<string, string> labels) => new(
        rule.AppId,
        rule.Name,
        rule.IsActive,
        rule.EventType,
        labels.GetValueOrDefault(rule.EventType),
        RuleData.Conditions(rule),
        RuleData.Actions(rule),
        rule.RunCount,
        rule.LastRunDate is { } last ? RuleData.Utc(last) : null,
        rule.LastError,
        rule.PausedReason,
        rule.Revision,
        RuleData.Utc(rule.CreateDate),
        RuleData.Utc(rule.UpdateDate));
}
