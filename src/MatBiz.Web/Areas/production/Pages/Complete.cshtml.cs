using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Web.Areas.Stock.Pages;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Production.Pages;

/// <summary>
/// Reports pieces of a started order as done (<c>/production/Complete?id=</c>): how many, whether the order ends with them, and the numbers other modules ask for (K-13:
/// serial numbers, batches) of the article and of every component.
/// </summary>
[RequireRight(ProductionModule.Write)]
public sealed class CompleteModel(ProductionOrderService orders, IBizHost host) : ProductionPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The id of the report: pressing the button twice makes one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>How many; 0 in the address asks for the numbers of what was used up without another piece.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Quantity { get; set; }

    /// <summary>For how many pieces the page showed what they take.</summary>
    [BindProperty]
    public string? Shown { get; set; }

    [BindProperty]
    public bool IsFinal { get; set; }

    /// <summary>What was typed into the fields of the extensions, by <c>&lt;extension&gt;.&lt;key&gt;</c>, for a component after <see cref="PrefixOf"/>.</summary>
    [BindProperty(Name = nameof(Ext))]
    public Dictionary<string, string?> Ext { get; set; } = [];

    public ProductionOrderDto Order { get; private set; } = null!;

    public CompletionForm Form { get; private set; } = null!;

    /// <summary>Whether the form shows fields nobody saw yet, and reported nothing for that.</summary>
    public bool HasNewFields { get; private set; }

    /// <summary>Whether more pieces than ordered take more of the components than the page said, and nothing was reported for that.</summary>
    public bool TakesMore { get; private set; }

    /// <summary>What stands before the names of the fields of a component.</summary>
    public static string PrefixOf(Guid component) => component.ToString("D") + "/";

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            Key = Guid.CreateVersion7();
            var asked = ProductionView.Read(Quantity, out _);
            IsFinal = asked == 0m;
            if (!await LoadAsync(asked, ct))
            {
                return NotFound();
            }

            Quantity = ProductionView.Field(Form.Quantity);
            return Page();
        },
        BackTo(ProductionView.Order(Id)));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await orders.FindAsync(Id, ct) is { } known && known.Outputs.Any(o => o.Id == Key))
            {
                // pressed twice: it is reported already
                return Done(known);
            }

            var quantity = Number(Quantity, nameof(Quantity));
            if (quantity is null && ModelState.IsValid)
            {
                AddError(nameof(Quantity), Text.T("production.Error.QuantityRequired"));
            }

            if (!await LoadAsync(quantity, ct))
            {
                return NotFound();
            }

            // another quantity takes other components: their fields are shown first, with everything that was typed. An empty field is posted too
            var unseen = Unseen(Form.Fields, string.Empty) || Form.Parts.Any(p => Unseen(p.Fields, PrefixOf(p.ComponentId)));
            if (ModelState.IsValid && unseen)
            {
                HasNewFields = true;
                return Page();
            }

            if (ModelState.IsValid && quantity > Form.Rest && ProductionView.Read(Shown, out _) != Form.Quantity)
            {
                TakesMore = true;
                return Page();
            }

            var input = new CompleteInput
            {
                RequestId = Key,
                Quantity = quantity,
                IsFinal = IsFinal,
                Extensions = Read(Form.Fields, string.Empty),
                Components = [.. Form.Parts.Select(p => new CompleteComponentInput(p.ComponentId, Read(p.Fields, PrefixOf(p.ComponentId))))],
            };
            if (!ModelState.IsValid)
            {
                return Page();
            }

            try
            {
                return Done(await orders.CompleteAsync(Id, input, Revision, ct));
            }
            catch (BizConflictException)
            {
                AddError(null, Text.T("production.Error.Conflict"));
                Revision = Order.Revision;
                return Page();
            }
        },
        ex =>
        {
            if (Form is null || ex.Code is "not_started" or "request_used")
            {
                return BackTo(ProductionView.Order(Id))(ex);
            }

            AddError(FieldOf(ex.Field), Said(ex));
            return Task.FromResult<IActionResult>(Page());
        });

    private RedirectResult Done(ProductionOrderDto order)
    {
        var made = order.Outputs.FirstOrDefault(o => o.Id == Key)?.Quantity ?? 0m;
        Flash(made > 0m ? Text.T("production.Flash.Completed", ProductionView.Quantity(made, order.Unit), order.ItemName) : Text.T("production.Flash.Closed", order.Number));
        return Redirect(ProductionView.Order(Id));
    }

    /// <summary>The field of the page for one of the service: <c>ext.…</c> of the article, <c>components[id].ext.…</c> of a component.</summary>
    private static string? FieldOf(string? field)
    {
        const string part = "components[";
        if (field is null)
        {
            return null;
        }

        if (field.StartsWith(LineExtensionsResult.Prefix, StringComparison.Ordinal))
        {
            return $"Ext[{field[LineExtensionsResult.Prefix.Length..]}]";
        }

        return field.StartsWith(part, StringComparison.Ordinal) && field.IndexOf("]." + LineExtensionsResult.Prefix, StringComparison.Ordinal) is > 0 and var end
            ? $"Ext[{field[part.Length..end]}/{field[(end + 2 + LineExtensionsResult.Prefix.Length)..]}]"
            : field;
    }

    private bool Unseen(IReadOnlyList<(string ExtensionId, LineFieldDto Field)> fields, string prefix) => fields
        .Where(f => f.Field.Type is not (LineFieldType.Bool or LineFieldType.Info)).GroupBy(f => f.ExtensionId, StringComparer.Ordinal)
        .Any(e => e.All(f => !Ext.ContainsKey(prefix + f.ExtensionId + "." + f.Field.Key)));

    private Dictionary<string, string?> Typed(string prefix) => Ext.Where(e => prefix.Length == 0 ? !e.Key.Contains('/', StringComparison.Ordinal) : e.Key.StartsWith(prefix, StringComparison.Ordinal))
        .ToDictionary(e => e.Key[prefix.Length..], e => e.Value, StringComparer.Ordinal);

    private IReadOnlyDictionary<string, JsonElement> Read(IReadOnlyList<(string ExtensionId, LineFieldDto Field)> fields, string prefix) =>
        StockView.Extensions(fields, Typed(prefix), key => AddError($"Ext[{prefix}{key}]", Text.T("production.Error.Number")));

    private async Task<bool> LoadAsync(decimal? quantity, CancellationToken ct)
    {
        if (await orders.FindAsync(Id, ct) is not { } order)
        {
            return false;
        }

        Order = order;
        Revision ??= order.Revision;
        Form = await orders.CompletionAsync(
            Id,
            quantity,
            IsFinal,
            new CompleteInput { Extensions = StockView.Typed(Typed(string.Empty)), Components = [.. order.Components.Select(c => new CompleteComponentInput(c.ComponentId, StockView.Typed(Typed(PrefixOf(c.ComponentId)))))] },
            ct);
        return true;
    }
}
