using System.Text;
using MatBiz.Modules.Crm.Data;
using MatBiz.Modules.Crm.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Crm.Pages.Customers;

/// <summary>The customers of the tenant: a toolbar (search, filter, sort) above, the table, the pager directly below, the actions below it on the left.</summary>
[RequirePermission(CrmModule.Permissions.Read)]
public sealed class IndexModel(CustomerService customers, IPlatformContext platform, IUserDirectory users, ILookups lookups, ICustomFields customFields) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(CrmModule.Permissions.Write);

    public bool CanExport => platform.Has(CrmModule.Permissions.Export);

    public bool IsFirst { get; private set; }

    public async Task OnGetAsync()
    {
        Head("Kunden", platform.TenantName, ("Vertrieb & Kunden", null), ("Kunden", null));
        var result = await ListBuilder.RunAsync(customers.Query(), Request, await SpecAsync(), HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        IsFirst = result.Toolbar.Total == 0;
        var owners = await users.NamesAsync(result.Items.Where(c => c.OwnerUserId is not null).Select(c => c.OwnerUserId!.Value));
        Table = TableModel.Of("customer-table", "Kunden", result.Items,
        [
            (new TableColumn("Kunde"), c => Ui.NameWithSub(c.Name, $"/crm/Customers/Details?id={c.Id}", c.Number)),
            (new TableColumn("Art", HideOnPhone: true), c => Ui.Text(Labels.Of(c.Kind))),
            (new TableColumn("Ort"), c => Ui.TextOrNone(string.Join(" ", new[] { c.PostalCode, c.City }.Where(s => !string.IsNullOrWhiteSpace(s))))),
            (new TableColumn("E-Mail", HideOnPhone: true), c => c.Email is null ? Ui.None : Ui.Link(c.Email, "mailto:" + c.Email)),
            (new TableColumn("Betreut von", HideOnPhone: true), c => Ui.Person(c.OwnerUserId is { } id ? owners.GetValueOrDefault(id) : null)),
            (new TableColumn("Status"), c => Ui.Pill(Labels.Of(c.Status), Labels.Tone(c.Status))),
        ],
        c => CanWrite
            ? [new RowAction("eye", "Öffnen", $"/crm/Customers/Details?id={c.Id}"), new RowAction("edit", "Bearbeiten", $"/crm/Customers/Edit?id={c.Id}")]
            : [new RowAction("eye", "Öffnen", $"/crm/Customers/Details?id={c.Id}")]);
        Table = Table with { EmptyIcon = "users" };
    }

    /// <summary>The list as it is filtered and sorted now, as CSV (all pages).</summary>
    public async Task<IActionResult> OnGetExportAsync()
    {
        if (!CanExport)
        {
            return Forbid();
        }

        var spec = await SpecAsync() with { PageSize = 100_000 };
        var result = await ListBuilder.RunAsync(customers.Query(), Request, spec, HttpContext.RequestAborted);
        var csv = CustomerService.ToCsv(result.Items);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"kunden-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    /// <summary>The address of the export with the tools of the list that are in effect.</summary>
    public string ExportUrl
    {
        get
        {
            var url = Toolbar.UrlWithout(string.Empty);
            return url + (url.Contains('?') ? "&" : "?") + "handler=Export";
        }
    }

    /// <summary>The list with the filters of the value lists (industry, group) of the tenant.</summary>
    private async Task<ListSpec<Customer>> SpecAsync()
    {
        var industries = (await lookups.ValuesAsync(CrmModule.Lists.Industry, false, HttpContext.RequestAborted)).Select(v => new FilterOption(v.Key, v.Label)).ToList();
        var groups = (await lookups.ValuesAsync(CrmModule.Lists.Group, false, HttpContext.RequestAborted)).Select(v => new FilterOption(v.Key, v.Label)).ToList();
        var spec = Spec();
        return spec with
        {
            Filters =
            [
                .. spec.Filters,
                new FilterSpec<Customer>("branche", "Branche", industries, (q, v) => q.Where(c => c.Industry == v)),
                new FilterSpec<Customer>("gruppe", "Kundengruppe", groups, (q, v) => q.Where(c => c.Group == v)),
                .. await CustomFieldFilters.ForAsync<Customer>(CrmModule.Records.Customer, c => c.CustomValues, customFields, lookups, HttpContext.RequestAborted),
            ],
        };
    }

    private static ListSpec<Customer> Spec() => new()
    {
        Id = "customers",
        Action = "/crm/Customers",
        Label = "Kunden",
        Noun = "Kunden",
        SearchPlaceholder = "Name, Nummer, E-Mail oder Ort …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(c => EF.Functions.ILike(c.Name, like) || EF.Functions.ILike(c.Number, like)
                || (c.Email != null && EF.Functions.ILike(c.Email, like)) || (c.City != null && EF.Functions.ILike(c.City, like))
                || (c.CustomText != null && EF.Functions.ILike(c.CustomText, like)));
        },
        Filters =
        [
            new FilterSpec<Customer>("status", "Status", ListBuilder.EnumOptions<CustomerStatus>(Labels.Of), (q, v) => q.Where(c => c.Status == Enum.Parse<CustomerStatus>(v))),
            new FilterSpec<Customer>("art", "Art", ListBuilder.EnumOptions<CustomerKind>(Labels.Of), (q, v) => q.Where(c => c.Kind == Enum.Parse<CustomerKind>(v))),
            new FilterSpec<Customer>("land", "Land", [new("DE", "Deutschland"), new("AT", "Österreich"), new("CH", "Schweiz")], (q, v) => q.Where(c => c.Country == v)),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<Customer>, bool, IOrderedQueryable<Customer>>)>
        {
            ["name"] = ("Name", (q, d) => d ? q.OrderByDescending(c => c.Name) : q.OrderBy(c => c.Name)),
            ["number"] = ("Kundennummer", (q, d) => d ? q.OrderByDescending(c => c.Number) : q.OrderBy(c => c.Number)),
            ["city"] = ("Ort", (q, d) => d ? q.OrderByDescending(c => c.City).ThenBy(c => c.Name) : q.OrderBy(c => c.City).ThenBy(c => c.Name)),
            ["created"] = ("Angelegt", (q, d) => d ? q.OrderByDescending(c => c.CreateDate) : q.OrderBy(c => c.CreateDate)),
        },
        DefaultSort = "name",
    };
}
