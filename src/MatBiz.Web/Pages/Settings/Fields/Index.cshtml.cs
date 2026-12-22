using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Fields;

/// <summary>
/// The custom fields of the company (<c>/Settings/Fields</c>): without <c>?type=</c> the kinds of record that carry them (of the modules that are
/// on), with it the fields of that kind, each with its own page. Only with <see cref="KernelRights.FieldsManage"/>.
/// </summary>
public sealed class IndexModel(IBizHost host, CustomFieldService fields) : SettingsPageModel(host)
{
    /// <summary>The kind of record whose fields are shown; null for the kinds.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Type { get; set; }

    /// <summary>The kinds of record with the number of their fields.</summary>
    public IReadOnlyList<(CustomFieldTargetDto Target, int Count)> Targets { get; private set; } = [];

    /// <summary>The kind of <see cref="Type"/>.</summary>
    public CustomFieldTargetDto? Target { get; private set; }

    /// <summary>The fields of <see cref="Type"/> that match the search.</summary>
    public IReadOnlyList<CustomFieldDto> Fields { get; private set; } = [];

    public ToolbarModel Toolbar { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.FieldsManage) is { } refused)
        {
            return refused;
        }

        var targets = await fields.TargetsAsync(ct);
        if (Type is null)
        {
            var counted = new List<(CustomFieldTargetDto, int)>();
            foreach (var target in targets)
            {
                counted.Add((target, (await fields.ListAsync(target.Type, ct)).Count));
            }

            Targets = counted;
            return Page();
        }

        Target = targets.FirstOrDefault(t => t.Type == Type);
        if (Target is null)
        {
            return NotFound();
        }

        var all = await fields.ListAsync(Type, ct);
        var search = ListQuery.Text(Request, "q");
        Fields = string.IsNullOrEmpty(search)
            ? all
            : [.. all.Where(f => Matches(f.Label, search) || Matches(f.Key, search) || Matches(f.Section, search))];
        Toolbar = new ToolbarModel
        {
            Id = "fields",
            Action = "/Settings/Fields",
            Label = Text.T("fields.Targets.Title"),
            Search = search,
            SearchPlaceholder = Text.T("fields.List.Search"),
            Noun = Text.T("fields.List.Noun"),
            NounOne = Text.T("fields.List.NounOne"),
            Total = all.Count,
            Matching = Fields.Count,
            Keep = new Dictionary<string, string?> { ["type"] = Type },
        };
        return Page();
    }

    /// <summary>The name of a kind of field.</summary>
    public static string TypeLabel(CustomFieldType type) => Text.T("fields.Type." + type);

    private static bool Matches(string? text, string search) => text?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true;
}
