using System.Collections.Concurrent;
using System.Globalization;
using MatBiz.Contracts.Shell;
using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Shell;

/// <summary>
/// A badge at the right end of a menu item (SHELL-14, port of generation 2's <c>NavBadge</c>): a count, <c>99+</c> above 99, or a dot for
/// "something needs a look" (empty <paramref name="Text"/>), in the tone of its meaning, with a text for screen readers.
/// </summary>
/// <param name="Text">The count as text; empty for a dot.</param>
/// <param name="Tone">The tone after its meaning.</param>
/// <param name="Label">What it means, for screen readers; null for none.</param>
public sealed record MenuBadge(string Text, MenuBadgeTone Tone = MenuBadgeTone.Accent, string? Label = null)
{
    // the most urgent tone first: a sum takes the tone of the most urgent badge
    private static readonly MenuBadgeTone[] Severity =
        [MenuBadgeTone.Error, MenuBadgeTone.Warn, MenuBadgeTone.Info, MenuBadgeTone.Accent, MenuBadgeTone.Ok, MenuBadgeTone.Plain];

    /// <summary>The highest count a badge shows; above it reads <c>99+</c>.</summary>
    public const int Most = 99;

    /// <summary>Whether it is a dot without a count.</summary>
    public bool IsDot => Text.Length == 0;

    /// <summary>A count: <c>99+</c> above 99.</summary>
    public static MenuBadge Count(int number, MenuBadgeTone tone = MenuBadgeTone.Accent, string? label = null) =>
        new(number > Most ? Most.ToString(CultureInfo.InvariantCulture) + "+" : Math.Max(0, number).ToString(CultureInfo.InvariantCulture), tone, label);

    /// <summary>A dot for "something needs a look".</summary>
    public static MenuBadge Dot(MenuBadgeTone tone = MenuBadgeTone.Accent, string? label = null) => new(string.Empty, tone, label);

    /// <summary>
    /// The badge of a closed parent: the sum of its children's counts in the tone of the most urgent one, or a dot of that tone when one of
    /// them is a dot; null without any badge.
    /// </summary>
    public static MenuBadge? Sum(IEnumerable<MenuBadge?> badges)
    {
        ArgumentNullException.ThrowIfNull(badges);
        var list = badges.OfType<MenuBadge>().ToList();
        if (list.Count == 0)
        {
            return null;
        }

        var tone = Severity.First(t => list.Any(b => b.Tone == t));
        var labels = list.Select(b => b.Label).OfType<string>().ToList();
        var label = labels.Count == 0 ? null : string.Join(", ", labels);
        if (list.Any(b => b.IsDot))
        {
            return Dot(tone, label);
        }

        return Count(list.Sum(b => int.Parse(b.Text.TrimEnd('+'), NumberStyles.None, CultureInfo.InvariantCulture)), tone, label);
    }

    /// <summary>The badge as the contract carries it.</summary>
    public MenuBadgeDto ToDto() => new(Text, Tone, Label);

    /// <summary>The badge of the contract.</summary>
    public static MenuBadge? From(MenuBadgeDto? dto) => dto is null ? null : new MenuBadge(dto.Text, dto.Tone, dto.Label);
}

/// <summary>
/// The badge of one menu item (the port of generation 2's <c>IMenuBadge</c>), registered by a module with
/// <see cref="MenuBadges.AddMenuBadge{TBadge}"/> (scoped). The menu asks it only while its item is shown (its module is on and the person
/// has the right), at most every 30 seconds per person and company until somebody changes something there; one that fails is left out.
/// </summary>
public interface IMenuBadge
{
    /// <summary>The address of the item (the <c>Href</c> of the module's <c>MenuEntry</c>).</summary>
    string Href { get; }

    /// <summary>The badge for the one who acts (<c>IBizHost.Actor</c>); null for none.</summary>
    Task<MenuBadge?> GetAsync(CancellationToken ct);
}

/// <summary>Registering badges of the menu.</summary>
public static class MenuBadges
{
    /// <summary>A badge of a menu item (scoped).</summary>
    public static IServiceCollection AddMenuBadge<TBadge>(this IServiceCollection services)
        where TBadge : class, IMenuBadge
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IMenuBadge, TBadge>();
        return services;
    }
}

/// <summary>
/// What the badges answered, for 30 seconds of the host's clock per person, company and address (one object for the application): the menu
/// is drawn on every page, a count need not be asked each time. Whoever changes something in a company forgets its answers (<see cref="Forget"/>),
/// so a count is right on the very next page.
/// </summary>
public sealed class MenuBadgeCache
{
    /// <summary>How long an answer is kept.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<(long? Person, long? Company, string Href), (MenuBadge? Badge, DateTimeOffset Until)> _answers = new();

    /// <summary>The kept answer for <paramref name="actor"/> and <paramref name="href"/>, when it is younger than <see cref="Lifetime"/>.</summary>
    internal bool TryGet(BizActor actor, string href, DateTimeOffset now, out MenuBadge? badge)
    {
        if (_answers.TryGetValue((actor.PersonId, actor.CompanyId, href), out var kept) && kept.Until > now)
        {
            badge = kept.Badge;
            return true;
        }

        badge = null;
        return false;
    }

    /// <summary>Keeps an answer.</summary>
    internal void Keep(BizActor actor, string href, MenuBadge? badge, DateTimeOffset now)
    {
        // an old answer of somebody else goes when the dictionary grows: a sweep now and then is enough
        if (_answers.Count > 4096)
        {
            foreach (var old in _answers.Where(a => a.Value.Until <= now).Select(a => a.Key).ToList())
            {
                _answers.TryRemove(old, out _);
            }
        }

        _answers[(actor.PersonId, actor.CompanyId, href)] = (badge, now + Lifetime);
    }

    /// <summary>Forgets the answers of <paramref name="company"/> for everybody: something was changed there.</summary>
    public void Forget(long? company)
    {
        foreach (var key in _answers.Keys.Where(k => k.Company == company))
        {
            _answers.TryRemove(key, out _);
        }
    }

    /// <summary>Forgets every answer (a module was switched, a test).</summary>
    public void Clear() => _answers.Clear();
}
