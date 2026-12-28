using System.Diagnostics.CodeAnalysis;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Items;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists;

/// <summary>What the pages of the price lists share: rights, numbers as a person types them, the answers of the pickers, and what a refusal of a service becomes.</summary>
public abstract class PricelistsPage(IBizHost host) : UiPageModel
{
    /// <summary>How many a picker offers at once.</summary>
    private const int PickSize = 20;

    /// <summary>The language of the person.</summary>
    protected string Language => BizLanguages.Normalize(host.Actor.Language);

    /// <summary>Whether the one who acts has <paramref name="right"/>.</summary>
    public bool Has(string right) => host.Actor.Has(right);

    /// <summary>The name in the form of a field of the service.</summary>
    protected virtual string FieldOf(string field) => field;

    /// <summary>The number typed into <paramref name="field"/>; null for an empty field, an error at the field for text that is none.</summary>
    protected decimal? ReadNumber(string? text, string field)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (DocumentFormat.TryRead(text, Language, out var value))
        {
            return value;
        }

        AddError(field, Text.T("pricelists.Error.Number"));
        return null;
    }

    /// <summary>Runs <paramref name="action"/> unless the form has an error already; null when it went through, else the answer: the page with what was refused at its field.</summary>
    protected async Task<IActionResult?> TryAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!ModelState.IsValid)
        {
            return Page();
        }

        try
        {
            await action();
            return null;
        }
        catch (BizException ex) when (ex.Code == BizActor.ForbiddenCode)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code is "not_found" or "module_off" && ex.Field is null)
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            AddError(ex.Field is { } field && ModelState.ContainsKey(FieldOf(field)) ? FieldOf(field) : null, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }
    }

    /// <summary>The items a picker offers.</summary>
    [SuppressMessage("Design", "CA1054:URI-like parameters should not be strings", Justification = "The text of a search.")]
    protected static async Task<IActionResult> OfferItemsAsync(IItemReader items, string? q, int? page, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(items);
        var number = Math.Max(1, page ?? 1);
        var found = await items.SearchAsync(q ?? string.Empty, Math.Min((number * PickSize) + 1, 100), null, ct);
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickSize).Take(PickSize).Select(i => new { value = i.AppId.ToString("D"), name = Named(i), description = i.UnitLabel }),
            more = found.Count > number * PickSize,
        });
    }

    /// <summary>The customers a picker offers.</summary>
    protected static async Task<IActionResult> OfferCustomersAsync(IContactReader contacts, string? q, int? page, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(contacts);
        var number = Math.Max(1, page ?? 1);
        var found = await contacts.SearchAsync(q, ContactRole.Customer, Math.Min((number * PickSize) + 1, 500), ct);
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickSize).Take(PickSize)
                .Select(c => new { value = c.AppId.ToString("D"), name = c.Name, description = string.IsNullOrEmpty(c.City) ? c.Number : c.Number + " \u00b7 " + c.City }),
            more = found.Count > number * PickSize,
        });
    }

    /// <summary>The chosen item as the picker shows it.</summary>
    protected static IReadOnlyList<Choice> ChosenItem(ItemRef? item) => item is null ? [] : [new Choice(item.AppId.ToString("D"), Named(item))];

    private static string Named(ItemRef item) => item.Number + " \u00b7 " + item.Name;
}
