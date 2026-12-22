using System.Globalization;
using System.Text.RegularExpressions;
using MatBiz.Automation;
using MatBiz.Automation.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.People;
using MatBiz.Domain.Automation;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Automation.Pages;

/// <summary>
/// A rule (<c>/automation/Edit</c>): new (without id, or from a template with <c>?template=</c>), change, delete. The trigger, up to ten
/// conditions and up to five actions; the fields of the chosen event and each action's parameters show as they are chosen (without script, the
/// form shows all and the server takes what fits). "Probelauf" works the rule out against the sample or a real event without saving or doing
/// anything. A new webhook's secret shows once, right after the save.
/// </summary>
[RequireRight(AutomationModule.Read)]
public sealed partial class EditModel(IBizHost host, RuleService rules, IPeopleReader people) : UiPageModel
{
    /// <summary>How many empty rows of conditions the form offers below the given ones.</summary>
    public const int SpareConditions = 2;

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>A template to start from (<c>welcome</c>, <c>cancelled</c>).</summary>
    [BindProperty(SupportsGet = true)]
    public string? Template { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The name the rule had when the form was shown (the heading).</summary>
    [BindProperty]
    public string? Shown { get; set; }

    /// <summary>The real event of the dry run; empty for the sample.</summary>
    [BindProperty]
    public Guid? DryEvent { get; set; }

    /// <summary>The rule as the form shows it.</summary>
    public RuleInput Input { get; private set; } = new();

    /// <summary>The stored rule (its runs, its pause); null for a new one.</summary>
    public RuleDto? Rule { get; private set; }

    /// <summary>The events to choose from.</summary>
    public IReadOnlyList<TriggerDto> Triggers { get; private set; } = [];

    /// <summary>The actions to choose from (those that can run now, and those the rule has).</summary>
    public IReadOnlyList<ActionDefinitionDto> Actions { get; private set; } = [];

    /// <summary>The templates whose event is there.</summary>
    public IReadOnlyList<RuleTemplateDto> Templates { get; private set; } = [];

    /// <summary>The persons of the company (the assignee of a point).</summary>
    public IReadOnlyList<Choice> People { get; private set; } = [];

    /// <summary>The real events of the chosen trigger a dry run can take.</summary>
    public IReadOnlyList<RecentEventDto> Recent { get; private set; } = [];

    /// <summary>The result of "Probelauf"; null before one.</summary>
    public DryRunDto? DryRun { get; private set; }

    /// <summary>The secrets made by this save (new webhooks); empty on every other answer.</summary>
    public IReadOnlyList<RuleSecretDto> Secrets { get; private set; } = [];

    /// <summary>Whether the person may change rules.</summary>
    public bool CanManage => host.Actor.Has(AutomationModule.Manage);

    /// <summary>The choices of the comparisons.</summary>
    public static IReadOnlyList<ConditionOperator> Operators { get; } = Enum.GetValues<ConditionOperator>();

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return NotFound();
        }

        if (Id is { } id)
        {
            if (await rules.FindAsync(id, ct) is not { } rule)
            {
                return NotFound();
            }

            Show(rule);
        }
        else if (Template is { Length: > 0 } key)
        {
            Input = (await rules.TemplatesAsync(ct)).FirstOrDefault(t => t.Key == key)?.Rule ?? new RuleInput();
        }

        await PrepareAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return NotFound();
        }

        if (!CanManage)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        await PrepareAsync(ct);
        Input = Read();
        RuleSavedDto saved;
        try
        {
            saved = await rules.SaveAsync(Input with { Id = Id, Revision = Revision }, ct);
        }
        catch (BizException ex)
        {
            AddError(FieldOf(ex.Field), Text.T(ex.TextKey, [.. ex.Args]));
            await PrepareAsync(ct);
            return Page();
        }

        if (saved.Secrets.Count == 0)
        {
            Flash(Text.T(Id is null ? "automation.Created" : "automation.Saved"));
            return Redirect("/automation");
        }

        // a new webhook: its secret shows on this answer only
        ModelState.Clear();
        Show(saved.Rule);
        Secrets = saved.Secrets;
        await PrepareAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostDryRunAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return NotFound();
        }

        await PrepareAsync(ct);
        Input = Read();
        try
        {
            DryRun = await rules.DryRunAsync(Input with { Id = Id }, DryEvent, ct);
        }
        catch (BizException ex)
        {
            AddError(FieldOf(ex.Field), Text.T(ex.TextKey, [.. ex.Args]));
        }

        await PrepareAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null || Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await rules.DeleteAsync(id, Revision, ct);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
            await PrepareAsync(ct);
            Input = Read();
            return Page();
        }

        Flash(Text.T("automation.Deleted"));
        return Redirect("/automation");
    }

    /// <summary>
    /// The name of the choice of the field of condition <paramref name="row"/> for <paramref name="trigger"/>: each trigger has its own list of
    /// fields, shown while it is chosen (<c>C0.Field@contacts.contact.created</c>).
    /// </summary>
    public static string FieldName(int row, string? trigger) => $"C{row}.Field@{trigger}";

    /// <summary>
    /// The fields of <paramref name="trigger"/> a condition can check, in words with the technical name as a hint; a field the rule names that
    /// the event does not have (any more) stays as its own choice.
    /// </summary>
    public IReadOnlyList<Choice> FieldChoices(TriggerDto trigger, string? current)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        var fields = trigger.Fields.Where(f => f.Simple).Select(f => new Choice(f.Name, f.Label, f.Name)).ToList();
        if (trigger.Type == Input.EventType && current is { Length: > 0 } && !fields.Any(f => string.Equals(f.Value, current, StringComparison.OrdinalIgnoreCase)))
        {
            fields.Add(new Choice(current, current, Text.T("automation.Condition.Unknown")));
        }

        return [new Choice(string.Empty, Text.T("automation.Condition.Choose")), .. fields];
    }

    /// <summary>The name of the field of a parameter: <c>A0.todo.title</c>.</summary>
    public static string ParamName(int slot, string action, string parameter) => $"A{slot}.{action}.{parameter}";

    /// <summary>The value of the parameter <paramref name="parameter"/> of the action in <paramref name="slot"/>, when that action is <paramref name="action"/>.</summary>
    public string? ParamValue(int slot, string action, string parameter) =>
        slot < Input.Actions.Count && Input.Actions[slot].Id == action && Input.Actions[slot].Parameters.TryGetValue(parameter, out var value) ? value : null;

    /// <summary>The trigger of the form; null for none.</summary>
    public TriggerDto? Trigger => Triggers.FirstOrDefault(t => t.Type == Input.EventType);

    /// <summary>The choices of the events: module and description.</summary>
    public IReadOnlyList<Choice> TriggerChoices =>
        [.. Triggers.Select(t => new Choice(t.Type, t.ModuleName + ": " + t.Description, t.Type))];

    /// <summary>The choices of the actions of one slot: the available ones, and the one it has.</summary>
    public IReadOnlyList<Choice> ActionChoices(int slot) =>
    [
        new Choice(string.Empty, Text.T("automation.Action.None")),
        .. Actions.Where(a => a.Available || (slot < Input.Actions.Count && Input.Actions[slot].Id == a.Id))
            .Select(a => new Choice(a.Id, (a.Group == ActionGroup.Status ? Text.T("automation.Group.Status") + ": " : string.Empty) + a.Label)),
    ];

    /// <summary>The choices of the comparisons.</summary>
    public static IReadOnlyList<Choice> OperatorChoices() =>
        [.. Operators.Select(o => new Choice(o.ToString(), Text.T("automation.Operator." + o)))];

    private void Show(RuleDto rule)
    {
        Rule = rule;
        Id = rule.Id;
        Revision = rule.Revision;
        Shown = rule.Name;
        Input = new RuleInput { Id = rule.Id, Name = rule.Name, IsActive = rule.IsActive, EventType = rule.EventType, Conditions = rule.Conditions, Actions = rule.Actions, Revision = rule.Revision };
    }

    private async Task PrepareAsync(CancellationToken ct)
    {
        Triggers = await rules.TriggersAsync(ct);
        Actions = await rules.ActionsAsync(ct);
        Templates = Id is null ? await rules.TemplatesAsync(ct) : [];
        People = [new Choice(string.Empty, Text.T("automation.Param.Assignee.None")), .. (await people.MembersAsync(ct)).Select(p => new Choice(p.PersonId.ToString(CultureInfo.InvariantCulture), p.Name))];
        if (Id is { } id && Rule is null)
        {
            Rule = await rules.FindAsync(id, ct);
        }

        Recent = string.IsNullOrEmpty(Input.EventType) ? [] : await rules.RecentEventsAsync(Input.EventType, ct: ct);
    }

    /// <summary>The rule of the posted form: rows of conditions without a field and slots without an action are left out.</summary>
    private RuleInput Read()
    {
        var form = Request.Form;
        var conditions = new List<ConditionDto>();
        for (var i = 0; i < RuleService.MaxConditions; i++)
        {
            var field = form[FieldName(i, form["EventType"].ToString())].ToString().Trim();
            if (field.Length == 0)
            {
                continue;
            }

            var op = Enum.TryParse<ConditionOperator>(form[$"C{i}.Operator"].ToString(), out var parsed) ? parsed : ConditionOperator.Equals;
            conditions.Add(new ConditionDto(field, op, form[$"C{i}.Value"].ToString()));
        }

        var actions = new List<ActionDto>();
        for (var i = 0; i < RuleService.MaxActions; i++)
        {
            var id = form[$"A{i}.Id"].ToString().Trim();
            if (id.Length == 0)
            {
                continue;
            }

            var definition = Actions.FirstOrDefault(a => a.Id == id);
            var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in definition?.Parameters ?? [])
            {
                parameters[p.Name] = form[ParamName(i, id, p.Name)].ToString();
            }

            var key = form[$"A{i}.Key"].ToString();
            actions.Add(new ActionDto(id, parameters, key.Length == 0 ? null : key));
        }

        return new RuleInput
        {
            Name = form["Name"].ToString(),
            IsActive = string.Equals(form["IsActive"].ToString().Split(',')[0], "true", StringComparison.OrdinalIgnoreCase),
            EventType = form["EventType"].ToString(),
            Conditions = conditions,
            Actions = actions,
        };
    }

    [GeneratedRegex(@"^(Conditions|Actions)\[(\d+)\](?:\.(.+))?$")]
    private static partial Regex IndexedField();

    /// <summary>The field of the form a rule names: <c>Conditions[1].Value</c> is <c>C1.Value</c>, <c>Actions[0].title</c> is <c>A0.todo.title</c>.</summary>
    private string? FieldOf(string? field)
    {
        if (field is null || IndexedField().Match(field) is not { Success: true } m)
        {
            return field;
        }

        var index = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        var rest = m.Groups[3].Success ? m.Groups[3].Value : null;
        if (m.Groups[1].Value == "Conditions")
        {
            // the form leaves empty rows out: the n-th condition is the n-th row with a field
            var row = RowOf(index);
            return rest is null or "Field" ? FieldName(row, Request.Form["EventType"].ToString()) : $"C{row}.{rest}";
        }

        var slot = SlotOf(index);
        var action = slot < RuleService.MaxActions ? Request.Form[$"A{slot}.Id"].ToString() : string.Empty;
        return rest is null or "Id" || action.Length == 0 ? $"A{slot}.Id" : ParamName(slot, action, rest);
    }

    private int RowOf(int index)
    {
        var seen = -1;
        for (var i = 0; i < RuleService.MaxConditions; i++)
        {
            if (Request.Form[FieldName(i, Request.Form["EventType"].ToString())].ToString().Trim().Length > 0 && ++seen == index)
            {
                return i;
            }
        }

        return index;
    }

    private int SlotOf(int index)
    {
        var seen = -1;
        for (var i = 0; i < RuleService.MaxActions; i++)
        {
            if (Request.Form[$"A{i}.Id"].ToString().Trim().Length > 0 && ++seen == index)
            {
                return i;
            }
        }

        return index;
    }
}
