using System.Globalization;
using MatBiz.Contracts.Home;
using MatBiz.Kernel.Modules;

namespace MatBiz.Kernel.Home;

/// <summary>
/// A tile of "Heute" (K-18), declared in a module's manifest with <see cref="HomeManifest.Tile{T}"/>. The kernel makes it per request in the
/// scope of the call (registered by the module, else built from its public constructor), asks it only while its module is on and the person has
/// <see cref="Permission"/>, one after the other, each with two seconds at most. A tile works in the company of <c>IBizHost.Actor</c> and gets by
/// with one query; the figures for the period are the module's, the page only hands <see cref="TileContext.From"/> and <see cref="TileContext.To"/> on.
/// </summary>
public interface ITile
{
    /// <summary>The id: the module, a dot, a name (<c>invoicing.receivables</c>, at most 100 characters). Layouts and industries name it.</summary>
    string Id { get; }

    /// <summary>The right a person needs to see it; null for every member of the company.</summary>
    string? Permission { get; }

    /// <summary>One or two columns.</summary>
    TileSize Size { get; }

    /// <summary>Its place when the company has no layout: smaller first (then the order of the modules).</summary>
    int Order { get; }

    /// <summary>What the tile shows for <paramref name="context"/>; null: nothing to show (the tile is left out).</summary>
    Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct);
}

/// <summary>
/// What a tile is asked for: the period, its first and last day and today, all in the time zone of the company; the language and the currency
/// of the company for the values (<see cref="Money"/>, <see cref="Number"/>) and the language of the person for the texts.
/// </summary>
/// <param name="Period">The period chosen on the page.</param>
/// <param name="From">The first day of the period.</param>
/// <param name="To">The last day of the period (inclusive).</param>
/// <param name="Today">Today.</param>
public sealed record TileContext(HomePeriod Period, DateOnly From, DateOnly To, DateOnly Today)
{
    /// <summary>The IANA time zone of the company.</summary>
    public string TimeZone { get; init; } = Hosting.BizActor.DefaultTimeZone;

    /// <summary>The language of the company: values are formatted in it (<c>de</c>, <c>en</c>).</summary>
    public string Language { get; init; } = Texts.BizLanguages.Default;

    /// <summary>The currency of the company (<c>EUR</c>).</summary>
    public string Currency { get; init; } = "EUR";

    /// <summary>The language of the person: texts are in it.</summary>
    public string TextLanguage { get; init; } = Texts.BizLanguages.Default;

    /// <summary>The culture of <see cref="Language"/>.</summary>
    public CultureInfo Culture => HomeClock.CultureOf(Language);

    /// <summary>The moment the period begins (UTC): the start of <see cref="From"/> in <see cref="TimeZone"/>.</summary>
    public DateTimeOffset StartUtc => HomeClock.StartOfDayUtc(From, TimeZone);

    /// <summary>The moment the period ends (UTC, exclusive): the start of the day after <see cref="To"/> in <see cref="TimeZone"/>.</summary>
    public DateTimeOffset EndUtc => HomeClock.StartOfDayUtc(To.AddDays(1), TimeZone);

    /// <summary>An amount in the currency of the company (<c>48.920,00 €</c>).</summary>
    public string Money(decimal amount) => HomeClock.Money(amount, Currency, Culture);

    /// <summary>A number in the language of the company (<c>1.234</c>).</summary>
    public string Number(decimal value) => value.ToString(value == decimal.Truncate(value) ? "N0" : "N2", Culture);

    /// <summary>A text of the catalogue in the language of the person.</summary>
    public string Text(string key, params object[] args) => Texts.Text.In(TextLanguage, key, args);
}

/// <summary>A tile in a manifest (<see cref="HomeManifest.Tile{T}"/>).</summary>
/// <param name="Implementation">The <see cref="ITile"/>.</param>
/// <param name="ModuleId">The module.</param>
public sealed record TileDefinition(Type Implementation, string ModuleId);

/// <summary>The declaration of K-18 in a module's manifest, through <see cref="ModuleBuilder.Add{T}"/>.</summary>
public static class HomeManifest
{
    /// <summary>A tile of "Heute", shown while the module is on.</summary>
    public static ModuleBuilder Tile<TTile>(this ModuleBuilder module)
        where TTile : class, ITile
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new TileDefinition(typeof(TTile), module.ModuleId));
    }
}
