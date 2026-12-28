using MatBiz.Contracts.Pricelists;
using MatBiz.Domain;
using MatBiz.Kernel.Texts;
using MatBiz.Pricelists;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Pricelists;

/// <summary>How the pages of the price lists write amounts, periods and states, and their addresses.</summary>
public static class PricelistsView
{
    /// <summary>What stands for nothing.</summary>
    public const string None = "\u2013";

    /// <summary>What of a limit is used, as a bar.</summary>
    /// <param name="Percent">The share in percent, above 100 when the limit is exceeded.</param>
    /// <param name="Share">The same for the bar, from 0 to 100.</param>
    /// <param name="Tone">Its colour; null for the usual one.</param>
    public sealed record Meter(int Percent, int Share, string? Tone);

    public static string List(Guid id, string? tab = null) => $"{PricelistsModule.Pages}/Details?id={id:D}" + (tab is null ? null : "&tab=" + tab);

    public static string Line(Guid list, Guid? line = null) => $"{PricelistsModule.Pages}/Lines/Edit?list={list:D}" + (line is { } id ? $"&id={id:D}" : null);

    public static string Contact(Guid id) => $"/contacts/Details?id={id:D}";

    public static string Credit(Guid contact) => $"{PricelistsModule.ContactCreditPage}?id={contact:D}";

    public static string Bin(Guid? id = null) => PricelistsModule.BinsPage + "/Edit" + (id is { } bin ? $"?id={bin:D}" : null);

    public static string Money(decimal? amount, string currency, string language) => amount is { } value ? DocumentFormat.Money(value, currency, language) : None;

    public static string Price(decimal price, string currency, string language) => DocumentFormat.Price(price, language) + "\u00a0" + DocumentFormat.Symbol(currency);

    /// <summary>The first and the last day a list applies; "unbefristet" without both.</summary>
    public static string Period(DateOnly? from, DateOnly? to, string language) => (from, to) switch
    {
        ({ } first, { } last) => DocumentFormat.Date(first, language) + "\u00a0\u2013 " + DocumentFormat.Date(last, language),
        ({ } first, null) => Text.T("pricelists.Period.From", DocumentFormat.Date(first, language)),
        (null, { } last) => Text.T("pricelists.Period.To", DocumentFormat.Date(last, language)),
        _ => Text.T("pricelists.Period.Always"),
    };

    /// <summary>What a list does today, with the class of its pill.</summary>
    public static (string Css, string Label) State(PriceListDto list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return !list.IsActive ? ("mat-pill", Text.T("pricelists.State.Inactive"))
            : list.AppliesToday ? ("mat-pill mat-pill--ok", Text.T("pricelists.State.Current"))
            : ("mat-pill mat-pill--warn", Text.T("pricelists.State.NotToday"));
    }

    /// <summary>What a credit says, the worst first, with the class of its pill; null when there is nothing to say.</summary>
    public static (string Css, string Label)? State(CreditStateDto credit)
    {
        ArgumentNullException.ThrowIfNull(credit);
        return credit switch
        {
            { IsBlocked: true } => ("mat-pill mat-pill--error", Text.T("pricelists.State.Blocked")),
            { IsOver: true } => ("mat-pill mat-pill--error", Text.T("pricelists.State.Over")),
            { Limit: not null, IsComplete: false } => ("mat-pill mat-pill--warn", Text.T("pricelists.State.Incomplete")),
            { Limit: not null } => ("mat-pill mat-pill--ok", Text.T("pricelists.State.Within")),
            _ => null,
        };
    }

    /// <summary>The bar of a credit; null without a limit.</summary>
    public static Meter? Used(CreditStateDto credit)
    {
        ArgumentNullException.ThrowIfNull(credit);
        if (credit.Limit is not { } limit)
        {
            return null;
        }

        // never "100 %" while something is left, and never within the limit when it is not
        var percent = limit == 0m ? (credit.Used > 0m ? 100m : 0m) : Math.Clamp(Math.Floor(credit.Used * 100m / limit), 0m, 9999m);
        return new Meter((int)percent, (int)Math.Min(percent, 100m), credit.IsOver ? "error" : percent >= 80m ? "warn" : null);
    }

    public static string Mode(PriceMode mode) => Text.T(mode == PriceMode.Net ? "pricelists.Mode.Net" : "pricelists.Mode.Gross");
}
