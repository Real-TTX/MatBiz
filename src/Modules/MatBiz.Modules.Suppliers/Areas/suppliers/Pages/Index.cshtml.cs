using System.Text;
using MatBiz.Modules.Suppliers.Data;
using MatBiz.Modules.Suppliers.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Suppliers.Pages;

/// <summary>The suppliers of the tenant: a toolbar (search, filter, sort) above, the table, the pager directly below, the actions below it on the left.</summary>
[RequirePermission(SuppliersModule.Permissions.Read)]
public sealed class IndexModel(SupplierService suppliers, IPlatformContext platform, ICustomFields customFields, ILookups lookups) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(SuppliersModule.Permissions.Write);

    public bool CanExport => platform.Has(SuppliersModule.Permissions.Export);

    public bool IsFirst { get; private set; }

    public async Task OnGetAsync()
    {
        Head("Lieferanten", platform.TenantName, ("Einkauf", null), ("Lieferanten", null));
        var result = await ListBuilder.RunAsync(suppliers.Query(), Request,
            await Spec().WithCustomFieldsAsync(SuppliersModule.Records.Supplier, s => s.CustomValues, customFields, lookups, HttpContext.RequestAborted), HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        IsFirst = result.Toolbar.Total == 0;
        Table = TableModel.Of("supplier-table", "Lieferanten", result.Items,
        [
            (new TableColumn("Lieferant"), s => Ui.NameWithSub(s.Name, $"/suppliers/Details?id={s.Id}", s.Number)),
            (new TableColumn("Ansprechpartner", HideOnPhone: true), s => Ui.TextOrNone(s.ContactName)),
            (new TableColumn("Ort"), s => Ui.TextOrNone(string.Join(" ", new[] { s.PostalCode, s.City }.Where(x => !string.IsNullOrWhiteSpace(x))))),
            (new TableColumn("Zahlungsziel", Numeric: true, HideOnPhone: true), s => Ui.Text(s.PaymentTermDays == 0 ? "sofort" : $"{s.PaymentTermDays} Tage")),
            (new TableColumn("Status"), s => Ui.Pill(Labels.Of(s.Status), Labels.Tone(s.Status))),
        ],
        s => CanWrite
            ? [new RowAction("eye", "Öffnen", $"/suppliers/Details?id={s.Id}"), new RowAction("edit", "Bearbeiten", $"/suppliers/Edit?id={s.Id}")]
            : [new RowAction("eye", "Öffnen", $"/suppliers/Details?id={s.Id}")]);
        Table = Table with { EmptyIcon = "building" };
    }

    /// <summary>The list as it is filtered and sorted now, as CSV (all pages).</summary>
    public async Task<IActionResult> OnGetExportAsync()
    {
        if (!CanExport)
        {
            return Forbid();
        }

        var spec = Spec() with { PageSize = 100_000 };
        var result = await ListBuilder.RunAsync(suppliers.Query(), Request, spec, HttpContext.RequestAborted);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(SupplierService.ToCsv(result.Items))).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"lieferanten-{DateTime.UtcNow:yyyyMMdd}.csv");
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

    private static ListSpec<Supplier> Spec() => new()
    {
        Id = "suppliers",
        Action = "/suppliers",
        Label = "Lieferanten",
        Noun = "Lieferanten",
        SearchPlaceholder = "Name, Nummer, E-Mail oder Ort …",
        Search = (q, text) =>
        {
            var like = SqlLike.Contains(text);
            return q.Where(s => EF.Functions.ILike(s.Name, like) || EF.Functions.ILike(s.Number, like) || (s.CustomText != null && EF.Functions.ILike(s.CustomText, like))
                || (s.Email != null && EF.Functions.ILike(s.Email, like)) || (s.City != null && EF.Functions.ILike(s.City, like)));
        },
        Filters =
        [
            new FilterSpec<Supplier>("status", "Status", ListBuilder.EnumOptions<SupplierStatus>(Labels.Of), (q, v) => q.Where(s => s.Status == Enum.Parse<SupplierStatus>(v))),
            new FilterSpec<Supplier>("land", "Land", [new("DE", "Deutschland"), new("AT", "Österreich"), new("CH", "Schweiz")], (q, v) => q.Where(s => s.Country == v)),
        ],
        Sorts = new Dictionary<string, (string, Func<IQueryable<Supplier>, bool, IOrderedQueryable<Supplier>>)>
        {
            ["name"] = ("Name", (q, d) => d ? q.OrderByDescending(s => s.Name) : q.OrderBy(s => s.Name)),
            ["number"] = ("Lieferantennummer", (q, d) => d ? q.OrderByDescending(s => s.Number) : q.OrderBy(s => s.Number)),
            ["city"] = ("Ort", (q, d) => d ? q.OrderByDescending(s => s.City).ThenBy(s => s.Name) : q.OrderBy(s => s.City).ThenBy(s => s.Name)),
            ["created"] = ("Angelegt", (q, d) => d ? q.OrderByDescending(s => s.CreateDate) : q.OrderBy(s => s.CreateDate)),
        },
        DefaultSort = "name",
    };
}
