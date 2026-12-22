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
/// doing anything. Reading needs <see cref="AutomationModule.Read"/>, every change <see cref="AutomationModule.Manage"/>.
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

    // the context is internal, so the constructor is too: the module registers a factory
    internal RuleService(IBizHost host, AutomationDbContext db, RuleEngine engine, IEventCatalog catalog, ISecretProtector protector, ICompanyReader companies, ITodoSink todos)
    {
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
        var labels = Labels();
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
        return rule is null ? null : ToDto(rule, Labels());
    }

    /// <summary>
    /// Creates a rule (<see cref="RuleInput.Id"/> null or an id that is new: the client's choice) or changes one, after every check. A new
    /// webhook gets its secret here, in the answer of this save only; a webhook that stays keeps its secret. Saving a rule as active ends a pause.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>conflict</c>; at the field: <c>required</c>, <c>too_long</c>, <c>too_many</c>, <c>invalid_trigger</c>,
    /// <c>invalid</c> (an action, a comparison, a parameter).
    /// </exception>
    public async Task<RuleSavedDto> SaveAsync(RuleInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _host.Actor.Demand(AutomationModule.Manage);
        RequireCompany();
        var (name, type, conditions, actions) = await CheckAsync(input, ct);

        var rule = input.Id is { } id ? await _db.Rule.FirstOrDefaultAsync(r => r.AppId == id, ct) : null;
        var wasPaused = false;
        if (rule is null)
        {
            rule = new Rule { AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7() };
            _db.Rule.Add(rule);
        }
        else
        {
            _db.ExpectRevision(rule, input.Revision);
            wasPaused = rule.PausedReason is not null;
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

        rule.Name = name;
        rule.EventType = type;
        rule.IsActive = input.IsActive;
        if (input.IsActive)
        {
            rule.PausedReason = null;
        }

        RuleData.Write(rule, conditions, stored, secrets, _protector);
        await _db.SaveChangesAsync(ct);
        if (wasPaused && input.IsActive)
        {
            await _todos.ResolveAsync(RuleEngine.PausedKey(rule.AppId), ct);
        }

        return new RuleSavedDto(ToDto(rule, Labels()), made);
    }

    /// <summary>Switches a rule on (which ends a pause) or off.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<RuleDto> SetActiveAsync(Guid id, bool active, CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Manage);
        var rule = await FindRuleAsync(id, ct);
        var wasPaused = rule.PausedReason is not null;
        rule.IsActive = active;
        if (active)
        {
            rule.PausedReason = null;
        }

        await _db.SaveChangesAsync(ct);
        if (wasPaused && active)
        {
            await _todos.ResolveAsync(RuleEngine.PausedKey(rule.AppId), ct);
        }

        return ToDto(rule, Labels());
    }

    /// <summary>Deletes a rule (softly: its runs keep their rule); a point about its pause is closed.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Manage);
        var rule = await FindRuleAsync(id, ct);
        _db.ExpectRevision(rule, revision);
        var wasPaused = rule.PausedReason is not null;
        _db.Rule.Remove(rule);
        await _db.SaveChangesAsync(ct);
        if (wasPaused)
        {
            await _todos.ResolveAsync(RuleEngine.PausedKey(rule.AppId), ct);
        }
    }

    /// <summary>
    /// The events a rule can wait for: those of the kernel and of the modules that are on in the company (newest version), never those of the
    /// automation; with their fields (<c>type</c> first) and a sample.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public Task<IReadOnlyList<TriggerDto>> TriggersAsync(CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Read);
        var language = _host.Actor.Language;
        var definitions = _catalog.Events.Where(e => e.ModuleId != ModuleIds.Automation).ToList();
        IReadOnlyList<TriggerDto> triggers =
        [
            .. _catalog.Describe()
                .Where(c => c.Module != ModuleIds.Automation)
                .GroupBy(c => c.Type, StringComparer.Ordinal)
                .Select(g => g.MaxBy(c => c.Version)!)
                .Select(c => new TriggerDto(
                    c.Type,
                    c.Module,
                    ModuleName(c.Module, language),
                    definitions.FirstOrDefault(d => d.Type == c.Type) is { } d ? Text.In(language, d.DescriptionKey) : c.Type,
                    [new EventFieldDto(RuleFields.TypeField, "string", false), .. c.Fields.Where(f => !string.Equals(f.Name, RuleFields.TypeField, StringComparison.OrdinalIgnoreCase))],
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

    /// <summary>The actions a rule can take (those of the modules that are on), with whether each can run now.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<ActionDefinitionDto>> ActionsAsync(CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Read);
        var language = _host.Actor.Language;
        var list = new List<ActionDefinitionDto>();
        foreach (var action in _engine.Actions().OrderBy(a => a.Group).ThenBy(a => a.Module == ModuleIds.Automation ? 0 : 1))
        {
            list.Add(new ActionDefinitionDto(
                action.Id,
                action.Module,
                Text.In(language, action.LabelKey),
                action.HintKey is { } hint ? Text.In(language, hint) : null,
                action.Group,
                [.. action.Parameters.Select(p => new ActionParameterDto(p.Name, Text.In(language, p.LabelKey), p.Kind, p.Required, p.HintKey is { } h ? Text.In(language, h) : null, p.Max))],
                await action.IsAvailableAsync(ct)));
        }

        return list;
    }

    /// <summary>
    /// Works <paramref name="input"/> out against the event <paramref name="eventId"/> (one the rules of the company ran for) or, without one,
    /// against the sample of the catalogue: the fields, each condition and what each action would do. Saves nothing, runs nothing.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>invalid_trigger</c>, <c>not_found</c> (an event that is gone).</exception>
    public async Task<DryRunDto> DryRunAsync(RuleInput input, Guid? eventId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _host.Actor.Demand(AutomationModule.Read);
        RequireCompany();
        var type = input.EventType?.Trim() ?? string.Empty;
        if (!(await TriggersAsync(ct)).Any(t => t.Type == type))
        {
            throw new BizException("invalid_trigger", "automation.Error.Trigger") { Field = nameof(RuleInput.EventType) };
        }

        var company = await _companies.CurrentAsync(ct);
        EventEnvelope envelope;
        if (eventId is { } real)
        {
            var json = await _db.RuleRun.AsNoTracking().Where(r => r.EventId == real && r.EventType == type).Select(r => r.Envelope).FirstOrDefaultAsync(ct)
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
        var conditions = (input.Conditions ?? [])
            .Select(c =>
            {
                var condition = new RuleCondition(c.Field ?? string.Empty, c.Operator, c.Value);
                return new DryRunConditionDto(c.Field ?? string.Empty, c.Operator, c.Value, fields.Field(c.Field ?? string.Empty)?.Text, condition.Matches(fields));
            })
            .ToList();
        var steps = await _engine.DescribeAsync(input.Id ?? Guid.Empty, input.Name?.Trim() ?? string.Empty, input.Actions ?? [], envelope, fields, company, ct);
        return new DryRunDto(
            type,
            eventId,
            eventId is null ? null : RuleData.Utc(envelope.OccurredUtc),
            fields.ToDictionary(f => f.Key, f => f.Value, StringComparer.OrdinalIgnoreCase),
            conditions.All(c => c.Matches),
            conditions,
            steps);
    }

    /// <summary>The last real events of <paramref name="eventType"/> the rules of the company ran for, newest first (for the dry run).</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<RecentEventDto>> RecentEventsAsync(string eventType, int take = 10, CancellationToken ct = default)
    {
        _host.Actor.Demand(AutomationModule.Read);
        if (_host.Actor.CompanyId is null || string.IsNullOrWhiteSpace(eventType))
        {
            return [];
        }

        var rows = await _db.RuleRun.AsNoTracking()
            .Where(r => r.EventType == eventType)
            .OrderByDescending(r => r.StartedDate).ThenByDescending(r => r.Id)
            .Take(take * 5)
            .Select(r => new { r.EventId, r.Envelope })
            .ToListAsync(ct);
        var recent = new List<RecentEventDto>();
        foreach (var row in rows.DistinctBy(r => r.EventId).Take(Math.Clamp(take, 1, 50)))
        {
            var envelope = EventEnvelope.FromJson(row.Envelope);
            var fields = RuleFields.Of(envelope.Type, envelope.Data, _host.Actor.Language);
            var summary = fields.Field("name")?.Text ?? fields.Field("title")?.Text ?? fields.Field("number")?.Text ?? string.Empty;
            recent.Add(new RecentEventDto(row.EventId, RuleData.Utc(envelope.OccurredUtc), summary));
        }

        return recent;
    }

    /// <summary>The checked parts of a rule: name, trigger, conditions and actions with their declared parameters only.</summary>
    private async Task<(string Name, string Type, List<ConditionDto> Conditions, List<(IAutomationAction Action, Dictionary<string, string> Parameters, string? Key)> Actions)> CheckAsync(
        RuleInput input, CancellationToken ct)
    {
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
        if (!(await TriggersAsync(ct)).Any(t => t.Type == type))
        {
            throw new BizException("invalid_trigger", "automation.Error.Trigger") { Field = nameof(RuleInput.EventType) };
        }

        var conditions = new List<ConditionDto>();
        var given = input.Conditions ?? [];
        if (given.Count > MaxConditions)
        {
            throw new BizException("too_many", "automation.Error.TooManyConditions", MaxConditions) { Field = nameof(RuleInput.Conditions) };
        }

        for (var i = 0; i < given.Count; i++)
        {
            var c = given[i];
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

            conditions.Add(new ConditionDto(field, c.Operator, value));
        }

        var wanted = input.Actions ?? [];
        if (wanted.Count == 0)
        {
            throw new BizException("required", "automation.Error.NoAction") { Field = nameof(RuleInput.Actions) };
        }

        if (wanted.Count > MaxActions)
        {
            throw new BizException("too_many", "automation.Error.TooManyActions", MaxActions) { Field = nameof(RuleInput.Actions) };
        }

        var actions = new List<(IAutomationAction, Dictionary<string, string>, string?)>();
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = $"{nameof(RuleInput.Actions)}[{i}]";
            var a = wanted[i];
            var action = _engine.Action(a.Id ?? string.Empty)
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

                parameters[p.Name] = value;
            }

            if (await action.ValidateAsync(parameters, ct) is { } problem)
            {
                throw new BizException("invalid", problem.TextKey, problem.Args) { Field = at + "." + problem.Parameter };
            }

            actions.Add((action, parameters, a.Key));
        }

        return (name, type, conditions, actions);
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

    /// <summary>The events of the modules that are on, in words, by type.</summary>
    private Dictionary<string, string> Labels()
    {
        var language = _host.Actor.Language;
        return _catalog.Events
            .GroupBy(e => e.Type, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => Text.In(language, g.MaxBy(e => e.Version)!.DescriptionKey), StringComparer.Ordinal);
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
