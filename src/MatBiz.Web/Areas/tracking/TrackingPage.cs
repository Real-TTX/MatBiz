using MatBiz.Contracts;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Stock;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking;
using MatBiz.Web.Documents;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tracking;

/// <summary>What the pages of the module share: who acts, and what a refusal of a service becomes.</summary>
public abstract class TrackingPage(IBizHost host) : UiPageModel
{
    /// <summary>Whether the one who acts has <paramref name="right"/>.</summary>
    public bool Has(string right) => host.Actor.Has(right);

    /// <summary>Whether the one who acts may name numbers and change batches.</summary>
    public bool CanWrite => Has(TrackingRights.Write);

    /// <summary>Whether the one who acts may block batches.</summary>
    public bool CanBlock => Has(TrackingRights.Block);

    /// <summary>Runs <paramref name="action"/>; what it refuses is shown at its field (<paramref name="fieldOf"/> names it in the form) and the page comes again.</summary>
    protected async Task<IActionResult> RunAsync(Func<Task<IActionResult>> action, Func<Task<IActionResult>> again, Func<string?, string?>? fieldOf = null)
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
            AddError(fieldOf is null ? ex.Field : fieldOf(ex.Field), Text.T(ex.TextKey, [.. ex.Args]));
            return await again();
        }
    }
}

/// <summary>The tabs of the module: each one a page of its own.</summary>
/// <param name="Active">The page: <c>Batches</c>, <c>Serials</c>, <c>Open</c> or <c>Expiring</c>.</param>
/// <param name="Open">The movements that wait for numbers.</param>
/// <param name="Expiring">The batches that expire soon or are over.</param>
public sealed record TrackingTabs(string Active, int Open, int Expiring);

/// <summary>A row of batches in a form.</summary>
public sealed class BatchRowForm
{
    public string? Number { get; set; }

    public string? Quantity { get; set; }

    public DateOnly? BestBefore { get; set; }
}

/// <summary>How the pages of the module write batches, serial numbers and movements, in the language of the page.</summary>
public static class TrackingView
{
    private static string Language => BizLanguages.Current;

    /// <summary>A quantity with its unit; a typographic minus.</summary>
    public static string Quantity(decimal quantity, string? unit = null)
    {
        var text = DocumentFormat.QuantityUnit(quantity, unit, Language);
        return text.StartsWith('-') ? "\u2212" + text[1..] : text;
    }

    /// <summary>A quantity with its sign.</summary>
    public static string Signed(decimal quantity, string? unit = null) => (quantity > 0m ? "+" : string.Empty) + Quantity(quantity, unit);

    /// <summary>A quantity as a form field takes it.</summary>
    public static string Field(decimal? quantity) => DocumentFormat.Quantity(quantity, Language);

    /// <summary>A quantity typed into a form; null for an empty field, <paramref name="valid"/> false for text that is no number.</summary>
    public static decimal? Read(string? text, out bool valid)
    {
        valid = string.IsNullOrWhiteSpace(text);
        if (valid)
        {
            return null;
        }

        valid = DocumentFormat.TryRead(text, Language, out var value) && Math.Abs(value) <= StockRules.MaxQuantity;
        return valid ? value : null;
    }

    /// <summary>A day; a dash for none.</summary>
    public static string Day(DateOnly? day) => DocumentFormat.Date(day, Language);

    /// <summary>The state of a batch, the most important first, and its pill.</summary>
    public static (string Key, string Label, string Css) State(BatchDto batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var (key, tone) = batch switch
        {
            { IsBlocked: true } => ("blocked", DocumentTone.Danger),
            { OnHand: 0m } => ("empty", DocumentTone.Neutral),
            { IsExpired: true } => ("expired", DocumentTone.Danger),
            { IsExpiring: true } => ("expiring", DocumentTone.Warning),
            _ => ("stocked", DocumentTone.Success),
        };
        return (key, Text.T("tracking.BatchState." + key), DocumentFormat.Pill(tone));
    }

    /// <summary>The state of a serial number and its pill.</summary>
    public static (string Label, string Css) State(SerialDto serial)
    {
        ArgumentNullException.ThrowIfNull(serial);
        return (Text.T("tracking.SerialStatus." + serial.Status), DocumentFormat.Pill(serial.Status switch
        {
            SerialStatus.InStock => DocumentTone.Success,
            SerialStatus.Out => DocumentTone.Info,
            _ => DocumentTone.Neutral,
        }));
    }

    /// <summary>How long a batch lasts: "in 12 Tagen", "seit 3 Tagen \u00fcber"; null without a date.</summary>
    public static string? Left(BatchDto batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        return batch.DaysLeft switch
        {
            null => null,
            0 => Text.T("tracking.Left.Today"),
            1 => Text.T("tracking.Left.Tomorrow"),
            -1 => Text.T("tracking.Left.Yesterday"),
            > 0 and var days => Text.T("tracking.Left.Days", days),
            var over => Text.T("tracking.Left.Over", -over!.Value),
        };
    }

    /// <summary>What a movement was: a document with its kind, a transfer with its target, else its kind.</summary>
    public static string Reference(IRecordLinks links, StockMovementKind kind, string? type, string? number)
    {
        ArgumentNullException.ThrowIfNull(links);
        return number is null ? Text.T("tracking.Kind." + kind)
            : type is null or "stock.stocktake" ? number
            : links.TypeOf(type) is { } known ? known.Label + " " + number : number;
    }

    /// <summary>The page of a document; null for none, and for one the reader may not see.</summary>
    public static string? Href(IRecordLinks links, string? type, Guid? id)
    {
        ArgumentNullException.ThrowIfNull(links);
        return type is not null && id is { } record ? links.HrefOf(new RecordRef(type, record)) : null;
    }

    /// <summary>The page of a batch.</summary>
    public static string Batch(Guid id) => TrackingModule.BatchDetailsPage + "?id=" + id.ToString("D");

    /// <summary>The form of a batch.</summary>
    public static string EditBatch(Guid id) => TrackingModule.BatchPage + "/Edit?id=" + id.ToString("D");

    /// <summary>The form that blocks a batch.</summary>
    public static string BlockBatch(Guid id) => TrackingModule.BatchPage + "/Block?id=" + id.ToString("D");

    /// <summary>The page of a serial number.</summary>
    public static string Serial(Guid id) => TrackingModule.SerialDetailsPage + "?id=" + id.ToString("D");

    /// <summary>The page that names the numbers of a movement.</summary>
    public static string Assign(Guid movement) => "/tracking/Assign?id=" + movement.ToString("D");

    /// <summary>The tab at an item.</summary>
    public static string Item(Guid item) => TrackingModule.ItemPage + "?id=" + item.ToString("D");
}

/// <summary>A part of the way of a batch or a serial number, as a card.</summary>
/// <param name="Key">What it is, for the page: <c>received</c>, <c>issued</c> or <c>moved</c>.</param>
/// <param name="Title">Its title.</param>
/// <param name="Empty">What stands there when nothing happened yet.</param>
/// <param name="Steps">The steps.</param>
/// <param name="Links">The ways to the documents.</param>
/// <param name="Unit">The unit of the item.</param>
/// <param name="FileHref">The list of those it went to as a file; null for none.</param>
public sealed record TrackingSteps(string Key, string Title, string Empty, IReadOnlyList<TraceStepDto> Steps, IRecordLinks Links, string? Unit, string? FileHref = null);
