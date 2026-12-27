using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// The manifest of a module as data, filled in <see cref="IBizModule.Describe"/>: every declaration is one contribution (a
/// <see cref="RightDefinition"/>, a <see cref="MenuEntry"/>, a <see cref="DatabaseDefinition"/> …), and <see cref="IModules.Contributions{T}"/>
/// hands out those of the modules that are on. It only collects: <see cref="ModuleRules.Problems"/> checks prefixes, duplicates and addresses
/// before the start goes on.
/// <para>
/// What is not built in comes through <see cref="Add{T}"/> with an extension method in a file of the package that owns it (value lists and
/// custom fields K-10, tiles K-18, mail templates K-20, document types V-04): nobody changes this class for a new kind of contribution.
/// </para>
/// </summary>
/// <param name="moduleId">The id of the module (<c>kernel</c> for the kernel's own manifest).</param>
public sealed class ModuleBuilder(string moduleId)
{
    private readonly List<object> _contributions = [];

    /// <summary>The id of the module the contributions belong to (the prefix of its keys).</summary>
    public string ModuleId { get; } = moduleId;

    /// <summary>Everything declared so far, in order.</summary>
    public IReadOnlyList<object> Contributions => _contributions;

    /// <summary>Any contribution: the seam for the kinds later packages bring (<c>Tile</c>, <c>Lookup</c>, <c>MailTemplate</c> …).</summary>
    public ModuleBuilder Add<T>(T contribution)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(contribution);
        _contributions.Add(contribution);
        return this;
    }

    /// <summary>
    /// A right (<c>&lt;id&gt;.thing.verb</c>, lower case, no dash) and the smallest default role that has it; with <paramref name="withModule"/> it is there only while
    /// that module is on too (one of <c>Uses</c>). Whoever has it has <paramref name="includes"/> as well.
    /// </summary>
    public ModuleBuilder Right(string key, string labelKey, RightLevel level, string? hintKey = null, string? withModule = null, IReadOnlyList<string>? includes = null) =>
        Add(new RightDefinition(key, labelKey, level, hintKey, ModuleId) { WithModule = withModule, Includes = includes ?? [] });

    /// <summary>Entries of the main menu, below <c>/&lt;id&gt;</c>.</summary>
    public ModuleBuilder Menu(params MenuEntry[] entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        foreach (var entry in entries)
        {
            Add(entry);
        }

        return this;
    }

    /// <summary>A feature the client sees while the module is on (<c>&lt;id&gt;.name</c>).</summary>
    public ModuleBuilder Feature(string name) => Add(new FeatureDefinition(name, ModuleId));

    /// <summary>A feature that is there only while <typeparamref name="TCondition"/> says so.</summary>
    public ModuleBuilder Feature<TCondition>(string name)
        where TCondition : class, IFeatureCondition =>
        Add(new FeatureDefinition(name, ModuleId, typeof(TCondition)));

    /// <summary>The database of the module: the schema is its id; registered and migrated by the kernel, also while the module is off.</summary>
    public ModuleBuilder Database<TContext>()
        where TContext : BizDbContext =>
        Add(new DatabaseDefinition(typeof(TContext), ModuleId, ModuleId));

    /// <summary>
    /// A read contract the module implements: per request it resolves to <typeparamref name="TImplementation"/> while the module is on, else to
    /// the empty implementation of <c>AddContractFallback</c>.
    /// </summary>
    public ModuleBuilder Provides<TContract, TImplementation>()
        where TContract : class
        where TImplementation : class, TContract =>
        Add(new ProvidedContract(typeof(TContract), typeof(TImplementation), ModuleId));

    /// <summary>Work in a rhythm: run every <paramref name="every"/> in each active company where the module is on.</summary>
    public ModuleBuilder Job<TJob>(TimeSpan every)
        where TJob : class, IModuleJob =>
        Add(new JobDefinition(typeof(TJob), every, ModuleId));

    /// <summary>
    /// An event the module publishes (<c>&lt;id&gt;.thing.happened</c>), its version and the text key of its description; <paramref name="right"/> guards its data when the
    /// right of its kind of record is not enough.
    /// </summary>
    public ModuleBuilder Event<TPayload>(string type, int version, string descriptionKey, string? right = null) =>
        Add(new EventDefinition(type, version, descriptionKey, typeof(TPayload), ModuleId, right));

    /// <summary>A handler for events of <paramref name="eventType"/> (<c>*</c> for all); it gets nothing while the module is off.</summary>
    public ModuleBuilder On<THandler>(string eventType)
        where THandler : class, IEventHandler =>
        Add(new EventSubscription(typeof(THandler), eventType, ModuleId));

    /// <summary>A setting of the module.</summary>
    public ModuleBuilder Setting(SettingDefinition setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        return Add(setting with { ModuleId = ModuleId });
    }

    /// <summary>A number range of the module and the pattern a company starts with.</summary>
    public ModuleBuilder NumberRange(string key, string labelKey, string defaultPattern) =>
        Add(new NumberRangeDefinition(key, labelKey, defaultPattern, ModuleId));

    /// <summary>An entry of the menu "New", below <c>/&lt;id&gt;</c>.</summary>
    public ModuleBuilder Create(string titleKey, string href, string icon, string? right = null, int order = 0) =>
        Add(new CreateEntry(titleKey, href, icon, right, order, ModuleId));

    /// <summary>
    /// A kind of record and its page (<paramref name="hrefTemplate"/> with <c>{id}</c>); <paramref name="right"/> to read it, <paramref name="decideRight"/>
    /// for whoever decides about it without that (<see cref="RecordTypeDefinition.DecideRight"/>), <paramref name="personal"/> when it is about a person of
    /// the company (<see cref="RecordTypeDefinition.IsPersonal"/>).
    /// </summary>
    public ModuleBuilder RecordType(string type, string labelKey, string icon, string hrefTemplate, string? right = null, string? decideRight = null, bool personal = false) =>
        Add(new RecordTypeDefinition(type, labelKey, icon, hrefTemplate, right, ModuleId, decideRight, personal));
}

/// <summary>The database of a module: its context and its schema (the id of the module).</summary>
/// <param name="ContextType">The context (a <see cref="BizDbContext"/>).</param>
/// <param name="Schema">The schema, without the host's prefix.</param>
/// <param name="ModuleId">The module.</param>
public sealed record DatabaseDefinition(Type ContextType, string Schema, string ModuleId);

/// <summary>A read contract a module implements.</summary>
/// <param name="Contract">The contract (an interface of <c>MatBiz.Contracts</c>).</param>
/// <param name="Implementation">The module's implementation, registered scoped by the kernel.</param>
/// <param name="ModuleId">The module.</param>
public sealed record ProvidedContract(Type Contract, Type Implementation, string ModuleId);

/// <summary>Work of a module in a rhythm.</summary>
/// <param name="JobType">The job (<see cref="IModuleJob"/>), registered scoped by the kernel.</param>
/// <param name="Every">How often it runs.</param>
/// <param name="ModuleId">The module.</param>
public sealed record JobDefinition(Type JobType, TimeSpan Every, string ModuleId);
