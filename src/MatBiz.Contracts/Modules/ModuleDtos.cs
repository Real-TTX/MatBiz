namespace MatBiz.Contracts.Modules;

/// <summary>Whether a module is proposed in every edition or off until somebody switches it on (ARCHITECTURE 4.1).</summary>
public enum ModuleTier
{
    /// <summary>A core module: on in a company until somebody switches it off.</summary>
    Core = 0,

    /// <summary>An extension: off until somebody switches it on.</summary>
    Extension = 1,
}

/// <summary>The area of the menu a module belongs to.</summary>
public enum ModuleArea
{
    /// <summary>Sales.</summary>
    Sales = 0,

    /// <summary>Goods.</summary>
    Goods = 1,

    /// <summary>Finance.</summary>
    Finance = 2,

    /// <summary>Operations.</summary>
    Operations = 3,
}

/// <summary>A module of the installation as a company sees it.</summary>
/// <param name="Id">The id (<see cref="ModuleIds"/>).</param>
/// <param name="Name">The name in the language of the reader.</param>
/// <param name="Description">The description in the language of the reader.</param>
/// <param name="Icon">An icon of the MatUi sprite.</param>
/// <param name="Tier">Core module or extension.</param>
/// <param name="Area">The area of the menu.</param>
/// <param name="Order">The place among the modules of its area.</param>
/// <param name="Requires">The modules it cannot run without.</param>
/// <param name="Uses">The modules it uses when they are on.</param>
/// <param name="IsOn">Whether it is on in the company.</param>
/// <param name="RequiredBy">The modules that are on and require it: while there is one, it cannot be switched off.</param>
/// <param name="Missing">The modules of <paramref name="Requires"/> (and theirs) that are off: switching on takes them along.</param>
public sealed record ModuleDto(
    string Id,
    string Name,
    string Description,
    string Icon,
    ModuleTier Tier,
    ModuleArea Area,
    int Order,
    IReadOnlyList<string> Requires,
    IReadOnlyList<string> Uses,
    bool IsOn,
    IReadOnlyList<string> RequiredBy,
    IReadOnlyList<string> Missing);

/// <summary>What switching a module would do in the company.</summary>
/// <param name="ModuleId">The module.</param>
/// <param name="Enable">On (true) or off (false).</param>
/// <param name="AlsoEnable">Switching on: the modules that are off and have to come along, those required first.</param>
/// <param name="BlockedBy">Switching off: the modules that are on and require it.</param>
/// <param name="CanSwitch">Whether it can be done (switching on always can, with <paramref name="AlsoEnable"/>).</param>
public sealed record ModuleSwitchPlanDto(string ModuleId, bool Enable, IReadOnlyList<string> AlsoEnable, IReadOnlyList<string> BlockedBy, bool CanSwitch);

/// <summary>The body of <c>POST modules/{id}/enable</c>.</summary>
/// <param name="WithRequirements">Switch on what the module requires and is off, too.</param>
public sealed record ModuleEnableInput(bool WithRequirements);

/// <summary>The payload of <see cref="ModuleEvents"/>.</summary>
/// <param name="ModuleId">The module that was switched.</param>
public sealed record ModuleEventPayload(string ModuleId);

/// <summary>The events of switching a module (published through the outbox of the kernel).</summary>
public static class ModuleEvents
{
    /// <summary>A module was switched on in a company.</summary>
    public const string Enabled = "kernel.module.enabled";

    /// <summary>A module was switched off in a company.</summary>
    public const string Disabled = "kernel.module.disabled";

    /// <summary>The version of the payload.</summary>
    public const int Version = 1;
}
