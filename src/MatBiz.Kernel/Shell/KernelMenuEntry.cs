using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Kernel.Shell;

/// <summary>Where an entry of the kernel stands in the menu.</summary>
public enum MenuPlace
{
    /// <summary>Above the areas ("Today", later "Tasks" of K-17).</summary>
    Top = 0,

    /// <summary>In the administration at the end ("Modules", "Connections", "Settings").</summary>
    Manage = 1,
}

/// <summary>
/// An entry of the menu that belongs to the kernel, not to a module (K-11), registered with
/// <see cref="KernelMenuEntries.AddKernelMenuEntry"/> by the package that owns its page. It shows only while its Razor page exists
/// (<see cref="IMenuPages"/>), so the order in which the packages are merged does not matter to the menu.
/// </summary>
/// <param name="Key">A unique key (<c>today</c>); a later entry with the same key replaces an earlier one.</param>
/// <param name="TitleKey">The text key of its title.</param>
/// <param name="Page">The Razor page (<c>/Index</c>, <c>/Settings/Index</c>); its address is the page without a last <c>/Index</c>.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Permission">The right of the company it needs (the actor needs a company then); null for every person.</param>
/// <param name="Place">Above the areas or in the administration.</param>
/// <param name="Order">Its place there.</param>
public sealed record KernelMenuEntry(string Key, string TitleKey, string Page, string Icon, string? Permission, MenuPlace Place, int Order)
{
    /// <summary>A condition beyond <see cref="Permission"/> (an <see cref="IMenuCondition"/>, registered scoped); null for none.</summary>
    public Type? Condition { get; init; }

    /// <summary>Further addresses the entry stands for when no other entry has them (the settings for <c>/Company</c>).</summary>
    public IReadOnlyList<string> Also { get; init; } = [];

    /// <summary>The address in the web: <see cref="Page"/> without a last <c>/Index</c> (<c>/Index</c> is <c>/</c>).</summary>
    public string Href => HrefOf(Page);

    /// <summary>The address of a Razor page: without a last <c>/Index</c>, <c>/</c> for the start page.</summary>
    public static string HrefOf(string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var path = page.EndsWith("/Index", StringComparison.Ordinal) ? page[..^"/Index".Length] : page;
        return path.Length == 0 ? "/" : path;
    }
}

/// <summary>A condition of an entry of the kernel that a right alone cannot say (only administrators, only with something to show).</summary>
public interface IMenuCondition
{
    /// <summary>Whether <paramref name="actor"/> sees the entry.</summary>
    Task<bool> IsVisibleAsync(BizActor actor, CancellationToken ct);
}

/// <summary>
/// Whether a Razor page exists in the application (a seam of the host: the standalone MatBiz asks its endpoints). The kernel's own
/// implementation says yes to every page; then every entry shows.
/// </summary>
public interface IMenuPages
{
    /// <summary>Whether the Razor page <paramref name="page"/> (<c>/Settings/Index</c>) exists.</summary>
    bool Exists(string page);
}

/// <summary>Registering entries of the kernel's menu.</summary>
public static class KernelMenuEntries
{
    /// <summary>An entry of the kernel's menu; a later one with the same key replaces an earlier one.</summary>
    public static IServiceCollection AddKernelMenuEntry(this IServiceCollection services, KernelMenuEntry entry)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Condition is { } condition)
        {
            if (!typeof(IMenuCondition).IsAssignableFrom(condition))
            {
                throw new ArgumentException($"The condition {condition.Name} of the menu entry '{entry.Key}' is no {nameof(IMenuCondition)}.", nameof(entry));
            }

            services.TryAddScoped(condition);
        }

        services.AddSingleton(entry);
        return services;
    }
}

/// <summary>The kernel's own <see cref="IMenuPages"/>: every page exists.</summary>
internal sealed class EveryMenuPage : IMenuPages
{
    public bool Exists(string page) => true;
}
