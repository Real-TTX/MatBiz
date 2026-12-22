using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Fields;

/// <summary>
/// A custom field of a kind of record (<c>/Settings/Fields/Edit?type=…</c>, with <c>&amp;id=</c> to change one). The key and the kind stay once the
/// field exists; a field is switched off instead of deleted. Only with <see cref="KernelRights.FieldsManage"/>.
/// </summary>
public sealed class EditModel(IBizHost host, CustomFieldService fields, LookupService lookups, IModules modules) : SettingsPageModel(host)
{
    /// <summary>The kind of record.</summary>
    [BindProperty(SupportsGet = true, Name = "type")]
    public string? RecordType { get; set; }

    /// <summary>The field; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Label { get; set; }

    [BindProperty]
    public string? Key { get; set; }

    [BindProperty]
    public CustomFieldType FieldType { get; set; }

    [BindProperty]
    public string? Section { get; set; }

    [BindProperty]
    public int SortOrder { get; set; }

    [BindProperty]
    public bool Required { get; set; }

    [BindProperty]
    public string? LookupKey { get; set; }

    [BindProperty]
    public string? ReferenceType { get; set; }

    [BindProperty]
    public string? Hint { get; set; }

    [BindProperty]
    public bool Active { get; set; } = true;

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The kind of record, as the company sees it.</summary>
    public CustomFieldTargetDto Target { get; private set; } = null!;

    /// <summary>The field as it is stored; null for a new one.</summary>
    public CustomFieldDto? Field { get; private set; }

    /// <summary>The kinds of a field.</summary>
    public IReadOnlyList<Choice> Types { get; } = [.. Enum.GetValues<CustomFieldType>().Select(t => new Choice(t.ToString(), IndexModel.TypeLabel(t)))];

    /// <summary>The value lists of the company.</summary>
    public IReadOnlyList<Choice> Lists { get; private set; } = [];

    /// <summary>The kinds of record a reference can point to.</summary>
    public IReadOnlyList<Choice> RecordTypes { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        if (Field is { } f)
        {
            (Label, Key, FieldType, Section, SortOrder, Required, LookupKey, ReferenceType, Hint, Active, Revision) =
                (f.Label, f.Key, f.Type, f.Section, f.SortOrder, f.Required, f.LookupKey, f.ReferenceType, f.Hint, f.Active, f.Revision);
        }
        else
        {
            var existing = await fields.ListAsync(Target.Type, ct);
            SortOrder = existing.Count == 0 ? 10 : existing.Max(x => x.SortOrder) + 10;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        try
        {
            await fields.SaveAsync(
                new CustomFieldInput
                {
                    Id = Id,
                    RecordType = Target.Type,
                    Key = Key,
                    Label = Label ?? string.Empty,
                    Type = FieldType,
                    Section = Section,
                    SortOrder = SortOrder,
                    Required = Required,
                    LookupKey = LookupKey,
                    ReferenceType = ReferenceType,
                    Hint = Hint,
                    Active = Active,
                },
                Revision,
                ct);
        }
        catch (BizException ex)
        {
            Show(ex is { Field: nameof(CustomFieldInput.Type) } ? new BizException(ex.Code, ex.TextKey, [.. ex.Args]) { Field = nameof(FieldType) } : ex);
            return Page();
        }

        Flash(Text.T(Id is null ? "fields.Edit.Created" : "fields.Edit.Saved"));
        return Redirect("/Settings/Fields?type=" + Uri.EscapeDataString(Target.Type));
    }

    private async Task<IActionResult?> LoadAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.FieldsManage) is { } refused)
        {
            return refused;
        }

        if ((await fields.TargetsAsync(ct)).FirstOrDefault(t => t.Type == RecordType) is not { } target)
        {
            return NotFound();
        }

        Target = target;
        if (Id is { } id)
        {
            Field = await fields.GetAsync(id, ct);
            if (Field is null || Field.RecordType != target.Type)
            {
                return NotFound();
            }
        }

        Lists = [.. (await lookups.ListsAsync(ct)).Select(l => new Choice(l.Key, l.IsOwn ? $"{l.Label} ({Text.T("fields.Lookups.Own")})" : l.Label))];
        RecordTypes =
        [
            .. modules.Contributions<RecordTypeDefinition>(Host.Actor.CompanyId)
                .Select(r => new Choice(r.Type, Text.T(r.LabelKey)))
                .OrderBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase),
        ];
        return null;
    }
}
