using System.Text.Json;
using MatBiz.Sdk.Ui;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Web.Pages.Admin;

/// <summary>
/// The audit log: every change of a record (by the module contexts, with the changed fields) and every action of the platform (sign-in, settings,
/// plugins), with person, tenant, address and correlation id. Searchable and filterable; never changed, pruned after the configured time.
/// </summary>
public sealed class AuditModel(PlatformDbContext db, ModuleRegistry registry) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public IReadOnlyList<AuditLog> Items { get; private set; } = [];

    public Dictionary<long, string> Tenants { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Head("Audit-Log", "Wer hat wann was geändert – in allen Mandanten.", ("Administration", null), ("Audit-Log", null));
        ViewData["Width"] = "wide";
        var sources = registry.Modules.Select(m => new FilterOption(m.Id, m.Module.Name)).ToList();
        var tenants = await db.Tenant.IgnoreQueryFilters().AsNoTracking().OrderBy(t => t.Name).ToListAsync();
        Tenants = tenants.ToDictionary(t => t.Id, t => t.Name);
        var spec = new ListSpec<AuditLog>
        {
            Id = "audit",
            Action = "/Admin/Audit",
            Label = "Audit-Log",
            Noun = "Einträge",
            SearchPlaceholder = "Person, Aktion, Datensatz, Korrelations-Id …",
            Search = (q, text) =>
            {
                var like = SqlLike.Contains(text);
                return q.Where(a => EF.Functions.ILike(a.Action, like) || (a.UserName != null && EF.Functions.ILike(a.UserName, like))
                    || (a.EntityType != null && EF.Functions.ILike(a.EntityType, like)) || (a.Summary != null && EF.Functions.ILike(a.Summary, like))
                    || (a.CorrelationId != null && EF.Functions.ILike(a.CorrelationId, like)));
            },
            Filters =
            [
                new FilterSpec<AuditLog>("quelle", "Modul", sources, (q, v) => q.Where(a => a.Source == v)),
                new FilterSpec<AuditLog>("mandant", "Mandant", [.. tenants.Select(t => new FilterOption(t.Id.ToString(), t.Name))], (q, v) => q.Where(a => a.TenantId == long.Parse(v))),
                new FilterSpec<AuditLog>("art", "Art", [new("created", "Angelegt"), new("updated", "Geändert"), new("deleted", "Gelöscht"), new("signin", "Anmeldungen")],
                    (q, v) => v == "signin" ? q.Where(a => a.Action.StartsWith("signin")) : q.Where(a => a.Action == v)),
            ],
            Sorts = new Dictionary<string, (string, Func<IQueryable<AuditLog>, bool, IOrderedQueryable<AuditLog>>)>
            {
                ["time"] = ("Zeit", (q, d) => d ? q.OrderByDescending(a => a.OccurredDate).ThenByDescending(a => a.Id) : q.OrderBy(a => a.OccurredDate).ThenBy(a => a.Id)),
            },
            DefaultSort = "time",
            DefaultDescending = true,
            PageSize = 50,
        };

        var result = await ListBuilder.RunAsync(db.AuditLog.AsNoTracking(), Request, spec, HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        Items = result.Items;
    }

    /// <summary>The changed fields of an entry, for the list below the entry.</summary>
    public static IReadOnlyList<(string Field, string? Value)> Changes(AuditLog entry)
    {
        if (string.IsNullOrEmpty(entry.Changes))
        {
            return [];
        }

        try
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, string?>>(entry.Changes) ?? [];
            return [.. values.Select(v => (v.Key, v.Value))];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string ActionText(string action) => action switch
    {
        "created" => "angelegt",
        "updated" => "geändert",
        "deleted" => "gelöscht",
        "signin" => "Anmeldung",
        "signin.totp" => "Anmeldung (2. Faktor)",
        "signout" => "Abmeldung",
        _ => action,
    };
}
