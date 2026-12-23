using MatBiz.Contracts;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Documents;
using MatUi.Razor;

namespace MatBiz.Web.Areas.Purchasing;

/// <summary>What the pages of purchasing have in common: rights, reading numbers, and an error of a service at the field it is about.</summary>
public abstract class PurchasingPage(IBizHost host) : UiPageModel
{
    /// <summary>The language of the person.</summary>
    protected string Language => BizLanguages.Normalize(host.Actor.Language);

    /// <summary>Whether the one who acts has <paramref name="right"/>.</summary>
    public bool Has(string right) => host.Actor.Has(right);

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

        AddError(field, Text.T("purchasing.Error.Number"));
        return null;
    }

    /// <summary>The whole number typed into <paramref name="field"/>, as <see cref="ReadNumber"/>.</summary>
    protected int? ReadWhole(string? text, string field)
    {
        if (ReadNumber(text, field) is not { } value)
        {
            return null;
        }

        if (value == decimal.Truncate(value) && Math.Abs(value) < 1_000_000m)
        {
            return (int)value;
        }

        AddError(field, Text.T("purchasing.Error.Whole"));
        return null;
    }

    /// <summary>Runs <paramref name="action"/> unless the form has an error already; what a service refuses stands at its field. Whether it went through.</summary>
    protected async Task<bool> TryAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!ModelState.IsValid)
        {
            return false;
        }

        try
        {
            await action();
            return true;
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return false;
        }
    }
}
