using MatBiz.Contracts.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// A module of MatBiz (ARCHITECTURE 4.1): a project <c>src/Modules/MatBiz.&lt;Name&gt;</c> with one public class that implements this,
/// usually through <see cref="BizModule"/>. The kernel finds it at the start (<see cref="ModuleDiscovery"/>), asks it to describe itself
/// (<see cref="Describe"/>), checks the description (<see cref="ModuleRules"/>), registers its services and migrates its schema; whether it is
/// on is decided per company (<see cref="IModules.IsOn"/>). A module knows the kernel and the contracts, never another module: what it needs of
/// another comes through read contracts and events, and <see cref="Requires"/> and <see cref="Uses"/> name only <see cref="ModuleIds"/>.
/// It has no API mapping here: the kernel knows no ASP.NET; its API is an <c>IModuleApi</c> in <c>MatBiz.Web/Api/&lt;id&gt;</c>.
/// </summary>
public interface IBizModule
{
    /// <summary>The id (<see cref="ModuleIds"/>): lower case letters and digits; area, API segment, schema and prefix of rights and events.</summary>
    string Id { get; }

    /// <summary>The text key of the name (<c>&lt;id&gt;.Module.Name</c>).</summary>
    string NameKey { get; }

    /// <summary>The text key of the description (<c>&lt;id&gt;.Module.Description</c>).</summary>
    string DescriptionKey { get; }

    /// <summary>An icon of the MatUi sprite.</summary>
    string Icon { get; }

    /// <summary>Core module (on until somebody switches it off) or extension (off until somebody switches it on).</summary>
    ModuleTier Tier { get; }

    /// <summary>The area of the menu.</summary>
    ModuleArea Area { get; }

    /// <summary>The place among the modules (and the tie-break of the order of requirements): lower first.</summary>
    int Order { get; }

    /// <summary>The modules it cannot run without: it starts after them and is off while one of them is off.</summary>
    IReadOnlyList<string> Requires { get; }

    /// <summary>The modules it uses when they are on (it asks <see cref="IModules.IsOn"/> or gets the empty read contract otherwise).</summary>
    IReadOnlyList<string> Uses { get; }

    /// <summary>What the module brings: rights, menu, features, its database, contracts, jobs, events, settings, number ranges …</summary>
    void Describe(ModuleBuilder module);

    /// <summary>
    /// The module's own services. What <see cref="Describe"/> declared (the database, the implementations of <c>Provides</c>, jobs,
    /// handlers, conditions) is registered by the kernel. Called for every installed module, on or off.
    /// </summary>
    void ConfigureServices(IServiceCollection services, ModuleContext context);

    /// <summary>
    /// Prepares the module in a company after it was switched on (also for a new company and for a module that came with an update):
    /// catches up through read contracts on what happened while it was off. Must be safe to run again; a failure leaves the module off.
    /// </summary>
    Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct);
}

/// <summary>The base class of a module with empty defaults: a module overrides what it brings.</summary>
public abstract class BizModule : IBizModule
{
    /// <inheritdoc />
    public abstract string Id { get; }

    /// <inheritdoc />
    public virtual string NameKey => Id + ".Module.Name";

    /// <inheritdoc />
    public virtual string DescriptionKey => Id + ".Module.Description";

    /// <inheritdoc />
    public virtual string Icon => "layers";

    /// <inheritdoc />
    public abstract ModuleTier Tier { get; }

    /// <inheritdoc />
    public abstract ModuleArea Area { get; }

    /// <inheritdoc />
    public virtual int Order => 100;

    /// <inheritdoc />
    public virtual IReadOnlyList<string> Requires => [];

    /// <inheritdoc />
    public virtual IReadOnlyList<string> Uses => [];

    /// <inheritdoc />
    public virtual void Describe(ModuleBuilder module)
    {
    }

    /// <inheritdoc />
    public virtual void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
    }

    /// <inheritdoc />
    public virtual Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>What the kernel tells a module when it registers its services.</summary>
/// <param name="ModuleId">The id of the module.</param>
/// <param name="Configuration">The configuration of the application.</param>
public sealed record ModuleContext(string ModuleId, IConfiguration Configuration);

/// <summary>What <see cref="IBizModule.OnEnabledAsync"/> gets.</summary>
/// <param name="CompanyId">The company the module was switched on in (also the company of <c>IBizHost.Actor</c>).</param>
/// <param name="Services">The services of the scope of the call.</param>
/// <param name="IsFirstTime">Whether the module was never on in this company before.</param>
public sealed record ModuleEnableContext(long CompanyId, IServiceProvider Services, bool IsFirstTime);

/// <summary>
/// A module that exists only in development and tests (the sample module): <see cref="ModuleDiscovery"/> takes it only when
/// <c>Modules:Sample</c> is on.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class DevelopmentModuleAttribute : Attribute;

/// <summary>A condition of a feature (<c>Feature&lt;TCondition&gt;(name)</c>): the feature is there only while it says yes.</summary>
public interface IFeatureCondition
{
    /// <summary>Whether the feature is available in <paramref name="companyId"/> (asked as the system of that company).</summary>
    Task<bool> IsAvailableAsync(long companyId, CancellationToken ct);
}

/// <summary>Work a module does in its rhythm (<c>Job&lt;TJob&gt;(every)</c>): <see cref="ModuleJobs"/> runs it per active company where the module is on.</summary>
public interface IModuleJob
{
    /// <summary>Does the work in the company of <c>IBizHost.Actor</c> (the system of that company).</summary>
    Task RunAsync(CancellationToken ct);
}
