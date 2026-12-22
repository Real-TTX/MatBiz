namespace MatBiz.Kernel.Platform;

/// <summary>
/// A value MatBiz shows to the platform (a tile of <c>GET /api</c> and its value in <c>GET /api/state</c>, C-01): counted over the whole installation, never a
/// name of a customer, an amount of a document or an address (the platform's key is one for the operation, not for the data of the companies).
/// </summary>
/// <param name="Key">The key of the tile: camelCase without a dot (<c>pendingEvents</c>).</param>
/// <param name="LabelKey">The text key of its label.</param>
/// <param name="Kind">How it is shown: <see cref="PlatformValueKinds"/>.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Value">The value: a number, a text, a time (<see cref="DateTimeOffset"/>) or null.</param>
/// <param name="WarnAbove">A number above which the value is a warning; null for none.</param>
public sealed record PlatformValue(string Key, string LabelKey, string Kind, string Icon, object? Value, double? WarnAbove = null)
{
    /// <summary>How the value stands, when its source knows better than <see cref="WarnAbove"/>: <c>ok</c>, <c>info</c>, <c>warn</c> or <c>error</c>.</summary>
    public string? Level { get; init; }

    /// <summary>The text key of a sentence for a value of the kind <c>status</c>; null for none.</summary>
    public string? TextKey { get; init; }
}

/// <summary>The kinds of a <see cref="PlatformValue"/> (the widgets of a tile in the platform contract).</summary>
public static class PlatformValueKinds
{
    public const string Number = "number";
    public const string Text = "text";
    public const string Time = "time";
    public const string Status = "status";
}

/// <summary>
/// Values of the kernel or of a module for the platform (C-01): the seam a package uses to add a tile without touching the description. Registered with
/// <see cref="PlatformServices.AddPlatformStateSource{T}"/>, resolved per call in a scope of its own and asked as the system of the installation (no company).
/// A source never asks <see cref="IPlatformCatalog"/>: the catalogue reads the sources while it makes its own snapshot.
/// </summary>
public interface IPlatformStateSource
{
    /// <summary>The module the values belong to; empty for the kernel and the host. Values of a module that is off in every company are left out.</summary>
    string Module { get; }

    /// <summary>The values, counted over every company.</summary>
    Task<IReadOnlyList<PlatformValue>> ReadAsync(CancellationToken ct = default);
}

/// <summary>Something that is wrong but does not stop MatBiz (<c>degraded</c> in <c>GET /api/health</c>).</summary>
/// <param name="Name">The name of the check (<c>backup</c>, <c>events</c>, <c>mail</c>).</param>
/// <param name="TextKey">The text key of one sentence that says what is wrong.</param>
/// <param name="Args">The values of its placeholders.</param>
public sealed record PlatformProblem(string Name, string TextKey, params object[] Args);

/// <summary>
/// A check for <c>GET /api/health</c> (C-01): it answers what is wrong now, quickly and without an outside call. Registered with
/// <see cref="PlatformServices.AddPlatformHealthSource{T}"/>; asked as the system of the installation.
/// </summary>
public interface IPlatformHealthSource
{
    /// <summary>The module the check belongs to; empty for the kernel and the host. The check of a module that is off in every company is left out.</summary>
    string Module { get; }

    /// <summary>What is wrong; empty when all is well.</summary>
    Task<IReadOnlyList<PlatformProblem>> CheckAsync(CancellationToken ct = default);
}

/// <summary>A row of a list for the home screen of a shell: a kind and a number, never a name of a customer or an amount.</summary>
/// <param name="TitleKey">The text key of its title.</param>
/// <param name="Args">The values of its placeholders.</param>
public sealed record PlatformListRow(string TitleKey, params object[] Args)
{
    /// <summary>The text key of a second line; null for none.</summary>
    public string? SubtitleKey { get; init; }

    /// <summary>An icon of the MatUi sprite.</summary>
    public string? Icon { get; init; }

    /// <summary>Where a click goes, an address of MatBiz.</summary>
    public string? Url { get; init; }

    /// <summary>When it is due or happened.</summary>
    public DateTimeOffset? Time { get; init; }

    /// <summary><c>ok</c>, <c>info</c>, <c>warn</c> or <c>error</c>.</summary>
    public string? Level { get; init; }
}

/// <summary>
/// A list widget for the administrators of a shell (C-01; the widget <c>todos</c> comes with K-17): rows from <see cref="ReadAsync"/>, at most eight are shown.
/// Registered with <see cref="PlatformServices.AddPlatformListSource{T}"/>; while none is registered, the widget is not in the description.
/// </summary>
public interface IPlatformListSource
{
    /// <summary>The id of the widget: camelCase (<c>todos</c>).</summary>
    string Id { get; }

    /// <summary>The module it belongs to; empty for the kernel.</summary>
    string Module { get; }

    /// <summary>The text key of the heading.</summary>
    string LabelKey { get; }

    /// <summary>An icon of the MatUi sprite next to the heading.</summary>
    string Icon { get; }

    /// <summary>Where a click on the heading goes, an address of MatBiz.</summary>
    string Url { get; }

    /// <summary>The rows, the most important first, over every company.</summary>
    Task<IReadOnlyList<PlatformListRow>> ReadAsync(CancellationToken ct = default);
}

/// <summary>A right as the platform gets it (<c>o.Permission</c>): the name of the right and the roles of the installation that have it without anyone giving it.</summary>
/// <param name="Name">The right (<c>sample.notes.read</c>); the platform's key is <see cref="Rights.PlatformKeys.ToPlatform"/> of it.</param>
/// <param name="LabelKey">The text key of its label.</param>
/// <param name="HintKey">The text key of its hint; null for none.</param>
/// <param name="DefaultRoles">The roles of the installation (<see cref="PlatformRoles"/>) that have it.</param>
public sealed record PlatformPermission(string Name, string LabelKey, string? HintKey, IReadOnlyList<string> DefaultRoles);

/// <summary>An entry of the menu of the launcher of a shell: an entry of the menu "New" of a module that is on somewhere.</summary>
/// <param name="LabelKey">The text key of its title.</param>
/// <param name="Href">The page that creates the record.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="ModuleId">The module that declared it.</param>
public sealed record PlatformQuickAction(string LabelKey, string Href, string Icon, string ModuleId);

/// <summary>A list widget as the description names it.</summary>
/// <param name="Id">The id of the widget.</param>
/// <param name="LabelKey">The text key of its heading.</param>
/// <param name="Icon">Its icon.</param>
/// <param name="Url">Where a click goes.</param>
public sealed record PlatformList(string Id, string LabelKey, string Icon, string Url);

/// <summary>
/// The roles of the installation as the platform names them (K-03 <c>AccountRole</c>): <see cref="Admin"/> has every right, <see cref="User"/> what the role
/// of a new member of a company has (<see cref="Rights.RoleRules.MemberRole"/>).
/// </summary>
public static class PlatformRoles
{
    public const string Admin = "admin";
    public const string User = "user";
}

/// <summary>The keys of the tiles the kernel itself counts (<see cref="IPlatformCatalog.StateAsync"/>).</summary>
public static class PlatformTiles
{
    /// <summary>The number of active companies.</summary>
    public const string Companies = "companies";

    /// <summary>The number of modules that are on in at least one active company.</summary>
    public const string ModulesOn = "modulesOn";
}
