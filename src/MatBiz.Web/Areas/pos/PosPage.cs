using MatBiz.Contracts;
using MatBiz.Contracts.Pos;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pos;
using MatBiz.Pos.Business;
using MatBiz.Web.Documents;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pos;

/// <summary>What the pages of the till share: who acts, amounts as a person types them, times where the person is, and what a refusal of a service becomes.</summary>
public abstract class PosPage(IBizHost host) : UiPageModel
{
    /// <summary>The language of the person.</summary>
    protected string Language => BizLanguages.Normalize(host.Actor.Language);

    /// <summary>Who stands at the till, for the script: the basket of somebody else is not taken over.</summary>
    public string Person => host.Actor.PersonId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>The company, for the script: a sale without an answer belongs to it.</summary>
    public string Company => host.Actor.CompanyId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>Whether the one who acts has <paramref name="right"/>.</summary>
    public bool Has(string right) => host.Actor.Has(right);

    /// <summary>The day and the time of an instant for the one who looks.</summary>
    public string Time(DateTime utc) => Local(utc).ToString("g", HomeClock.CultureOf(Language));

    /// <summary>The time of day of an instant.</summary>
    public string Clock(DateTime utc) => Local(utc).ToString("t", HomeClock.CultureOf(Language));

    /// <summary>Runs <paramref name="action"/>; what it refuses is shown at its field and the page comes again (<paramref name="again"/>).</summary>
    protected async Task<IActionResult> RunAsync(Func<Task<IActionResult>> action, Func<Task<IActionResult>> again)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(again);
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await again();
        }
    }

    /// <summary>The amount in a field.</summary>
    /// <exception cref="BizException"><c>invalid_amount</c> at <paramref name="field"/>.</exception>
    protected decimal Typed(string? text, string field) =>
        DocumentFormat.TryRead(text, Language, out var amount) ? amount : throw new BizException("invalid_amount", "pos.Error.Amount") { Field = field };

    /// <summary>The receipt of a sale, shown by the browser: from there it goes to the printer.</summary>
    protected async Task<IActionResult> ReceiptAsync(SaleService sales, Guid id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sales);
        try
        {
            var file = await sales.ReceiptPdfAsync(id, ct);
            Response.Headers.ContentDisposition = "inline; filename=\"" + string.Concat(file.FileName.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')) + "\"";
            return File(file.Content, file.ContentType);
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
    }

    private DateTime Local(DateTime utc) => HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), host.Actor.TimeZone);
}

/// <summary>How the pages of the till write sales and shifts, in the language of the page.</summary>
public static class PosView
{
    private static string Language => BizLanguages.Current;

    /// <summary>An amount with its currency.</summary>
    public static string Money(decimal amount, string currency) => DocumentFormat.Money(amount, currency, Language);

    /// <summary>Where a sale stands, and its pill.</summary>
    public static (string Label, string Css) State(PosSaleListItem sale)
    {
        ArgumentNullException.ThrowIfNull(sale);
        return sale switch
        {
            { Kind: TillSaleKind.Cancellation } => (Text.T("pos.SaleKind.Cancellation"), DocumentFormat.Pill(DocumentTone.Neutral)),
            { CancelledById: not null } => (Text.T("pos.State.Cancelled"), DocumentFormat.Pill(DocumentTone.Danger)),
            _ => (Text.T("pos.State.Paid"), DocumentFormat.Pill(DocumentTone.Success)),
        };
    }

    /// <summary>Where a shift stands, and its pill.</summary>
    public static (string Label, string Css) State(PosShiftDto shift)
    {
        ArgumentNullException.ThrowIfNull(shift);
        return (Text.T("pos.ShiftState." + shift.State), DocumentFormat.Pill(shift.State == TillShiftState.Open ? DocumentTone.Info : DocumentTone.Neutral));
    }

    /// <summary>The ways a sale was paid.</summary>
    public static string Payments(PosSaleListItem sale)
    {
        ArgumentNullException.ThrowIfNull(sale);
        return sale.Payments.Count == 0 ? "\u2013" : string.Join(", ", sale.Payments.Select(p => p.Label).Distinct(StringComparer.Ordinal));
    }

    /// <summary>The name of a shift: its number once it is closed.</summary>
    public static string Name(PosShiftDto shift)
    {
        ArgumentNullException.ThrowIfNull(shift);
        return shift.ClosingNumber is { } number ? Text.T("pos.Shift.Closing", number) : Text.T("pos.Shift.Running");
    }

    /// <summary>The colour of a difference: missing money is red.</summary>
    public static string? Tone(decimal? difference) => difference switch { < 0m => "mat-text-danger", > 0m => "mat-text-warning", _ => null };

    /// <summary>The page of a sale.</summary>
    public static string Sale(Guid id) => PosModule.SalePage + "?id=" + id.ToString("D");

    /// <summary>The receipt of a sale as a PDF.</summary>
    public static string Receipt(Guid id) => PosModule.SalePage + "?handler=Receipt&id=" + id.ToString("D");

    /// <summary>The same for the one who sold it, at the till: it asks for no right to read what others sold.</summary>
    public static string OwnReceipt(Guid id) => PosModule.Pages + "?handler=Receipt&id=" + id.ToString("D");

    /// <summary>The page of a shift.</summary>
    public static string Shift(Guid id) => PosModule.ShiftPage + "?id=" + id.ToString("D");

    /// <summary>The till <paramref name="id"/>.</summary>
    public static string Till(Guid id) => PosModule.Pages + "?register=" + id.ToString("D");
}
