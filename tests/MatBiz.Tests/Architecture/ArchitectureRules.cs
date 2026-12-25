using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Tests.Architecture;

/// <summary>
/// The rules of ARCHITECTURE section 3 as small functions: in go assemblies, types, project files or folders, out comes the list of
/// violations, each naming what breaks the rule so that it is found without searching (a type, or <c>path:line</c>). The tests expect an
/// empty list; <c>ArchitectureRulesTests</c> shows each rule against a type that breaks it on purpose (namespace <see cref="BadNamespace"/>).
/// </summary>
public static partial class ArchitectureRules
{
    /// <summary>The namespace of the types that break the rules on purpose; the real tests never look at it.</summary>
    public const string BadNamespace = "MatBiz.Tests.Architecture.Bad";

    /// <summary>The only part of ASP.NET Core the kernel and the modules may reference (ARCHITECTURE section 3).</summary>
    public static readonly IReadOnlyList<string> AllowedAspNetCore = ["Microsoft.AspNetCore.DataProtection.Abstractions"];

    private const string DbContextName = "Microsoft.EntityFrameworkCore.DbContext";

    private static readonly string[] MigrationNames =
        ["Microsoft.EntityFrameworkCore.Migrations.Migration", "Microsoft.EntityFrameworkCore.Infrastructure.ModelSnapshot"];

    // ---------------------------------------------------------------- layers

    /// <summary>
    /// The domain references nothing but the framework (<c>System.*</c>) and <paramref name="pureDomainPackages"/>; its project file has no
    /// project reference, no framework reference and no other package.
    /// </summary>
    public static IReadOnlyList<string> DomainReferences(Assembly domain, string projectFile, IReadOnlyCollection<string> pureDomainPackages)
    {
        var violations = References(domain)
            .Where(r => !IsFramework(r) && !pureDomainPackages.Contains(r))
            .Select(r => $"{Layers.Name(domain)} references {r}")
            .ToList();
        violations.AddRange(ProjectItems(projectFile)
            .Where(i => i.Kind != "PackageReference" || !pureDomainPackages.Contains(i.Include))
            .Select(i => $"{i.Where}: {i.Kind} {i.Include}"));
        return violations;
    }

    /// <summary>The contracts reference the framework, <c>MatBiz.Domain</c> and the pure domain packages it brings; their project file only the domain project.</summary>
    public static IReadOnlyList<string> ContractsReferences(Assembly contracts, string projectFile, IReadOnlyCollection<string> pureDomainPackages)
    {
        var violations = References(contracts)
            .Where(r => !IsFramework(r) && r != "MatBiz.Domain" && !pureDomainPackages.Contains(r))
            .Select(r => $"{Layers.Name(contracts)} references {r}")
            .ToList();
        violations.AddRange(ProjectItems(projectFile)
            .Where(i => i.Kind != "ProjectReference" || ProjectName(i.Include) != "MatBiz.Domain")
            .Select(i => $"{i.Where}: {i.Kind} {i.Include}"));
        return violations;
    }

    /// <summary>
    /// Below the pages there is no web: <paramref name="assemblies"/> (kernel, modules) and <paramref name="projectFiles"/> reference no
    /// <c>Microsoft.AspNetCore.*</c> but <see cref="AllowedAspNetCore"/>, no framework reference, neither <c>MatBiz.Web</c> nor the host <c>MatBiz</c>.
    /// </summary>
    public static IReadOnlyList<string> WebBelowThePages(IEnumerable<Assembly> assemblies, IEnumerable<string> projectFiles)
    {
        var violations = assemblies
            .SelectMany(a => References(a).Where(IsWeb).Select(r => $"{Layers.Name(a)} references {r}"))
            .ToList();
        violations.AddRange(projectFiles
            .SelectMany(ProjectItems)
            .Where(i => i.Kind == "FrameworkReference"
                        || (i.Kind == "PackageReference" && IsWeb(i.Include))
                        || (i.Kind == "ProjectReference" && IsWeb(ProjectName(i.Include))))
            .Select(i => $"{i.Where}: {i.Kind} {i.Include}"));
        return violations;

        static bool IsWeb(string name) =>
            name is "MatBiz" or "MatBiz.Web"
            || (name.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal) && !AllowedAspNetCore.Contains(name));
    }

    /// <summary>The lines of <c>.cs</c> files below <paramref name="folders"/> that name the request (<c>HttpContext</c>, <c>IHttpContextAccessor</c>, <c>HttpRequest</c>, <c>HttpResponse</c>); comment lines do not count.</summary>
    public static IReadOnlyList<string> RequestInSource(IEnumerable<string> folders) =>
        [.. folders
            .SelectMany(f => Repo.SourceFiles(f, ".cs"))
            .SelectMany(Lines)
            .Where(l => !IsCommentLine(l.Text) && RequestRegex().IsMatch(l.Text))
            .Select(l => $"{l.Where}: {l.Text.Trim()}")];

    /// <summary>
    /// <paramref name="assembly"/> (MatBiz.Web, the host) references no EF Core and no Npgsql, and the types it uses (its type references in
    /// the metadata) come from no EF Core namespace and no MatBiz namespace <c>*.Data</c> or <c>*.Models</c>; <paramref name="exceptions"/>
    /// names allowed assemblies or types (<c>Namespace.Type</c>).
    /// </summary>
    public static IReadOnlyList<string> DataReferences(Assembly assembly, IReadOnlyCollection<string> exceptions)
    {
        var name = Layers.Name(assembly);
        var violations = References(assembly)
            .Where(r => (r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) || r.StartsWith("Npgsql", StringComparison.Ordinal))
                        && !exceptions.Contains(r))
            .Select(r => $"{name} references {r}")
            .ToList();
        violations.AddRange(TypeReferences(assembly)
            .Where(t => (t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) || IsDataNamespace(t.Namespace))
                        && !exceptions.Contains(t.FullName))
            .Select(t => $"{name} uses {t.FullName}"));
        return violations;
    }

    /// <summary><c>InternalsVisibleTo</c> in <paramref name="assemblies"/> names test projects (<c>*.Tests</c>) only.</summary>
    public static IReadOnlyList<string> InternalsOpenedToOthers(IEnumerable<Assembly> assemblies) =>
        [.. assemblies.SelectMany(a => a.GetCustomAttributes<InternalsVisibleToAttribute>()
            .Select(v => v.AssemblyName.Split(',')[0].Trim())
            .Where(n => !n.EndsWith(".Tests", StringComparison.Ordinal))
            .Select(n => $"{Layers.Name(a)} opens its internals to {n}"))];

    // ---------------------------------------------------------------- modules

    /// <summary>The MatBiz assemblies and projects a module may know.</summary>
    public static readonly IReadOnlyList<string> AllowedForModules = ["MatBiz.Kernel", "MatBiz.Contracts", "MatBiz.Domain"];

    /// <summary>
    /// No module references another module (assembly or project file; packages are fine, MatBiz packages only those of
    /// <see cref="AllowedForModules"/>), and the kernel references no module (it knows the contracts and the domain only).
    /// </summary>
    public static IReadOnlyList<string> ModuleReferences(IEnumerable<Assembly> modules, IEnumerable<string> moduleProjects, Assembly kernel, string kernelProject)
    {
        // V-07: a module's assembly may name types of MatBiz.Rendering only through the kernel's seam IPrintCustomizer (its print model); its
        // project never references the package (RenderingReferences)
        var violations = modules
            .SelectMany(m => References(m).Where(r => IsMatBiz(r) && !AllowedForModules.Contains(r) && r != RenderingName).Select(r => $"{Layers.Name(m)} references {r}"))
            .ToList();
        violations.AddRange(moduleProjects
            .SelectMany(ProjectItems)
            .Where(i => (i.Kind == "ProjectReference" && !AllowedForModules.Contains(ProjectName(i.Include)))
                        || (i.Kind == "PackageReference" && IsMatBiz(i.Include) && !AllowedForModules.Contains(i.Include)))
            .Select(i => $"{i.Where}: {i.Kind} {i.Include}"));

        // V-07: the paper package is a layer of its own below the kernel (it knows no MatBiz project)
        string[] kernelMay = ["MatBiz.Contracts", "MatBiz.Domain", RenderingName];
        violations.AddRange(References(kernel).Where(r => IsMatBiz(r) && !kernelMay.Contains(r)).Select(r => $"{Layers.Name(kernel)} references {r}"));
        violations.AddRange(ProjectItems(kernelProject)
            .Where(i => i.Kind == "ProjectReference" && !kernelMay.Contains(ProjectName(i.Include)))
            .Select(i => $"{i.Where}: {i.Kind} {i.Include}"));
        return violations;
    }

    /// <summary>The paper package (V-07).</summary>
    public const string RenderingName = "MatBiz.Rendering";

    /// <summary>
    /// The paper package <c>MatBiz.Rendering</c> (V-07) is a layer of its own: it references no MatBiz assembly or project (only the framework and
    /// its drawer), and only the kernel takes it: <c>MatBiz.Web</c> neither references it nor names it in its project, no module project names it.
    /// </summary>
    public static IReadOnlyList<string> RenderingReferences(Assembly rendering, string renderingProject, Assembly web, IEnumerable<string> otherProjects)
    {
        var violations = References(rendering).Where(IsMatBiz).Select(r => $"{RenderingName} references {r}").ToList();
        violations.AddRange(ProjectItems(renderingProject)
            .Where(i => i.Kind is "ProjectReference" or "FrameworkReference" || IsMatBiz(i.Include))
            .Select(i => $"{i.Where}: {i.Kind} {i.Include}"));
        violations.AddRange(References(web).Where(r => r == RenderingName).Select(r => $"{Layers.Name(web)} references {r}"));
        violations.AddRange(otherProjects
            .SelectMany(ProjectItems)
            .Where(i => (i.Kind == "ProjectReference" && ProjectName(i.Include) == RenderingName) || (i.Kind == "PackageReference" && i.Include == RenderingName))
            .Select(i => $"{i.Where}: {i.Kind} {i.Include}"));
        return violations;
    }

    /// <summary>The writer of e-invoices in the paper package (V-08).</summary>
    public const string EInvoiceWriterName = "MatBiz.Rendering.EInvoicing.EInvoiceWriter";

    /// <summary>
    /// Only the kernel writes e-invoices (V-08): no other of <paramref name="assemblies"/> names <see cref="EInvoiceWriterName"/> (a module may name the
    /// print model of the paper package through <c>IPrintCustomizer</c>, never its writer; the XML comes from the issue, <c>IDocumentOutput.XmlAsync</c>).
    /// </summary>
    public static IReadOnlyList<string> EInvoiceWriterCallers(IEnumerable<Assembly> assemblies, Assembly kernel) =>
        [.. assemblies
            .Where(a => a != kernel)
            .Where(a => TypeReferences(a).Any(t => t.FullName == EInvoiceWriterName))
            .Select(a => $"{Layers.Name(a)} uses {EInvoiceWriterName}")];

    /// <summary>
    /// Every module folder has <c>Business/</c> and no pages: no <c>.cshtml</c>, no <c>.razor</c>, no <c>wwwroot</c>. A module with tables has
    /// <c>Models/</c> and <c>Data/</c> too; one whose records are documents of the kernel (V-06) has neither.
    /// </summary>
    public static IReadOnlyList<string> ModuleFolders(IEnumerable<string> moduleFolders)
    {
        var violations = new List<string>();
        foreach (var folder in moduleFolders)
        {
            var where = Repo.Relative(folder);
            var has = new[] { "Models", "Data", "Business" }.ToDictionary(f => f, f => Directory.Exists(Path.Combine(folder, f)));
            violations.AddRange(has
                .Where(f => !f.Value && (f.Key == "Business" || has["Models"] || has["Data"]))
                .Select(f => $"{where}: the folder {f.Key}/ is missing"));
            violations.AddRange(Repo.SourceFiles(folder, ".cshtml", ".razor").Select(f => $"{Repo.Relative(f)}: a page in a module"));
            if (Directory.Exists(Path.Combine(folder, "wwwroot")))
            {
                violations.Add($"{where}/wwwroot: static files in a module");
            }
        }

        return violations;
    }

    /// <summary>
    /// Every folder <c>Areas/&lt;id&gt;</c> and <c>Api/&lt;id&gt;</c> of <paramref name="webFolder"/> (except <c>Api/kernel</c>) belongs to one of
    /// <paramref name="moduleIds"/> (exactly, lower case), and the module has its texts <c>Resources/Texts/&lt;id&gt;.&lt;language&gt;.json</c>.
    /// </summary>
    /// <param name="webFolder">The folder of the pages.</param>
    /// <param name="moduleIds">The ids of the modules.</param>
    /// <param name="domainTexts">Modules whose texts stand in <c>MatBiz.Domain</c>, because the rules there need a part of them and a key stands in one file only.</param>
    public static IReadOnlyList<string> AreaAndApiFolders(string webFolder, IReadOnlyCollection<string> moduleIds, IReadOnlyCollection<string>? domainTexts = null)
    {
        var folders = new[] { "Areas", "Api" }
            .Select(f => Path.Combine(webFolder, f))
            .Where(Directory.Exists)
            .SelectMany(Directory.EnumerateDirectories)
            .Where(d => !(Path.GetFileName(Path.GetDirectoryName(d)) == "Api" && string.Equals(Path.GetFileName(d), "kernel", StringComparison.OrdinalIgnoreCase)))
            .Order(StringComparer.Ordinal);

        var violations = new List<string>();
        foreach (var folder in folders)
        {
            var id = Path.GetFileName(folder);
            if (!moduleIds.Contains(id))
            {
                violations.Add($"{Repo.Relative(folder)}: no module has the id \"{id}\" (modules: {string.Join(", ", moduleIds)})");
                continue;
            }

            violations.AddRange(BizLanguages.Codes
                .Select(language => Path.Combine(domainTexts?.Contains(id) == true ? Path.Combine(Repo.Root, "src", "MatBiz.Domain") : webFolder, "Resources", "Texts", $"{id}.{language}.json"))
                .Where(file => !File.Exists(file))
                .Select(file => $"{Repo.Relative(folder)}: the texts {Repo.Relative(file)} are missing"));
        }

        return violations;
    }

    /// <summary>The modules of <paramref name="assemblies"/> (development modules too): what <c>ModuleDiscovery</c> finds in them.</summary>
    public static IReadOnlyList<IBizModule> ModulesOf(IEnumerable<Assembly> assemblies) =>
        [.. assemblies.SelectMany(a => ModuleDiscovery.Instantiate(a, development: true))];

    /// <summary>
    /// Every module's id is one of <see cref="ModuleIds"/>, and every text key of its manifest (name, description, rights, menu, "New",
    /// events, settings, number ranges, record types) is in <paramref name="keys"/>.
    /// </summary>
    public static IReadOnlyList<string> ModuleIdsAndTexts(IEnumerable<IBizModule> modules, IReadOnlySet<string> keys)
    {
        var violations = new List<string>();
        foreach (var module in modules)
        {
            var type = module.GetType().FullName;
            if (!ModuleIds.All.Contains(module.Id))
            {
                violations.Add($"{type}: the id \"{module.Id}\" is not in ModuleIds");
            }

            var manifest = ModuleManifest.Describe(module);
            IEnumerable<string?> used =
            [
                module.NameKey,
                module.DescriptionKey,
                .. manifest.Of<RightDefinition>().SelectMany(r => new[] { r.LabelKey, r.HintKey }),
                .. manifest.Of<MenuEntry>().SelectMany(e => e.Flatten()).Select(e => e.TitleKey),
                .. manifest.Of<CreateEntry>().Select(e => e.TitleKey),
                .. manifest.Of<MatBiz.Kernel.Events.EventDefinition>().Select(e => e.DescriptionKey),
                .. manifest.Of<SettingDefinition>().SelectMany(s => s.Options.Select(o => o.LabelKey).Concat([s.LabelKey, s.HintKey, s.Group])),
                .. manifest.Of<NumberRangeDefinition>().Select(n => n.LabelKey),
                .. manifest.Of<RecordTypeDefinition>().Select(r => r.LabelKey),
            ];
            violations.AddRange(used.OfType<string>().Distinct().Where(k => !keys.Contains(k)).Select(k => $"{type}: the text \"{k}\" is not in the catalogue"));
        }

        return violations;
    }

    // ---------------------------------------------------------------- data

    /// <summary>The types of <paramref name="assemblies"/>, without the ones of <see cref="BadNamespace"/> and without the compiler's own.</summary>
    public static IEnumerable<Type> TypesOf(IEnumerable<Assembly> assemblies) =>
        assemblies.SelectMany(a => a.GetTypes())
            .Where(t => !(t.Namespace ?? string.Empty).StartsWith(BadNamespace, StringComparison.Ordinal)
                        && !t.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false));

    /// <summary>
    /// No type of <paramref name="types"/> is public that derives from <c>DbContext</c> or <c>Migration</c> (or the model snapshot), lives in
    /// a MatBiz namespace <c>*.Data</c> or <c>*.Models</c>, or is the entity of a <c>DbSet&lt;T&gt;</c> of any context; <paramref name="exceptions"/>
    /// are full type names.
    /// </summary>
    public static IReadOnlyList<string> PublicDataTypes(IEnumerable<Type> types, IReadOnlyCollection<string> exceptions)
    {
        var all = types.ToList();
        var violations = new List<string>();
        foreach (var type in all.Where(t => t.IsVisible && !exceptions.Contains(t.FullName!)))
        {
            if (IsDbContext(type))
            {
                violations.Add($"{type.FullName} is public and a DbContext");
            }
            else if (IsMigration(type))
            {
                violations.Add($"{type.FullName} is public and a migration");
            }
            else if (IsDataNamespace(type.Namespace))
            {
                violations.Add($"{type.FullName} is public in the namespace {type.Namespace}");
            }
        }

        const BindingFlags Everything = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var context in all.Where(IsDbContext))
        {
            violations.AddRange(context.GetProperties(Everything)
                .Select(p => p.PropertyType)
                .Where(t => t.IsGenericType && t.GetGenericTypeDefinition().FullName == "Microsoft.EntityFrameworkCore.DbSet`1")
                .Select(t => t.GetGenericArguments()[0])
                .Where(e => e.IsVisible && !exceptions.Contains(e.FullName!) && !IsDataNamespace(e.Namespace))
                .Select(e => $"{e.FullName} is public and a DbSet of {context.FullName}"));
        }

        return violations;
    }

    /// <summary>
    /// No line of the <c>.cs</c> files <paramref name="files"/> switches the query filter <c>Company</c> off: no <c>IgnoreQueryFilters()</c>
    /// without names (it switches every filter off) and none that names the filter (<c>"Company"</c>, <c>CompanyFilter</c>). Switching
    /// <c>SoftDelete</c> off by name is fine. Comment lines do not count.
    /// </summary>
    public static IReadOnlyList<string> CompanyFilterSwitchedOff(IEnumerable<string> files) =>
        [.. files
            .SelectMany(Lines)
            .Where(l => !IsCommentLine(l.Text) && SwitchesCompanyFilterOff(l.Text))
            .Select(l => $"{l.Where}: {l.Text.Trim()}")];

    /// <summary>Whether a line of code switches the query filter <c>Company</c> off (see <see cref="CompanyFilterSwitchedOff"/>).</summary>
    public static bool SwitchesCompanyFilterOff(string line) =>
        IgnoreQueryFiltersRegex().Matches(line).Any(m =>
            (m.Groups["close"].Success && m.Groups["names"].Value.Trim().Length == 0) || m.Groups["names"].Value.Contains("Company", StringComparison.Ordinal));

    /// <summary>The services: the public types of a MatBiz namespace <c>*.Business</c> of the modules and the public types of the kernel (without DbContexts and migrations).</summary>
    public static IEnumerable<Type> Services(IEnumerable<Assembly> modules, Assembly kernel) =>
        TypesOf(modules).Where(t => t.IsVisible && HasSegment(t.Namespace, "Business"))
            .Concat(TypesOf([kernel]).Where(t => t.IsVisible && !IsDbContext(t) && !IsMigration(t)));

    /// <summary>
    /// The public methods, properties, fields and constructors of <paramref name="services"/> take and return no <c>IQueryable</c>, no
    /// <c>DbSet</c>, no <c>Expression</c>, nothing of EF Core and nothing of a namespace <c>*.Data</c> or <c>*.Models</c>, also not inside
    /// <c>Task&lt;&gt;</c>, lists, arrays or other generic arguments.
    /// </summary>
    public static IReadOnlyList<string> LeakingServiceMembers(IEnumerable<Type> services, IReadOnlyCollection<string> exceptions)
    {
        const BindingFlags Visible = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var violations = new List<string>();
        foreach (var service in services.Where(s => !exceptions.Contains(s.FullName!)))
        {
            var signatures = new List<(string Member, Type Type)>();
            foreach (var method in service.GetMethods(Visible).Where(m => !m.IsSpecialName))
            {
                signatures.Add(($"{method.Name}()", method.ReturnType));
                signatures.AddRange(method.GetParameters().Select(p => ($"{method.Name}({p.Name})", p.ParameterType)));
            }

            foreach (var property in service.GetProperties(Visible).Where(p => p.GetMethod?.IsPublic == true || p.SetMethod?.IsPublic == true))
            {
                signatures.Add((property.Name, property.PropertyType));
                signatures.AddRange(property.GetIndexParameters().Select(p => ($"this[{p.Name}]", p.ParameterType)));
            }

            signatures.AddRange(service.GetFields(Visible).Select(f => (f.Name, f.FieldType)));
            signatures.AddRange(service.GetConstructors(Visible & ~BindingFlags.Static)
                .SelectMany(c => c.GetParameters().Select(p => ($"new({p.Name})", p.ParameterType))));

            foreach (var (member, type) in signatures)
            {
                if (Unfold(type).Select(LeakReason).FirstOrDefault(r => r is not null) is { } reason)
                {
                    violations.Add($"{service.FullName}.{member}: {Show(type)} ({reason})");
                }
            }
        }

        return violations;
    }

    /// <summary>
    /// The constructors (any visibility) of <paramref name="services"/> take what comes from MatBiz (not the web, not the host),
    /// <c>System.*</c>, <c>Microsoft.Extensions.*</c> or the abstractions of data protection: who acts comes from <c>IBizHost</c>, never from the request.
    /// </summary>
    public static IReadOnlyList<string> ServiceDependencies(IEnumerable<Type> services, IReadOnlyCollection<string> exceptions)
    {
        const BindingFlags Constructors = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        return [.. services
            .Where(s => s.IsClass && !exceptions.Contains(s.FullName!))
            .SelectMany(s => s.GetConstructors(Constructors).SelectMany(c => c.GetParameters()).Select(p => (Service: s, Parameter: p)))
            .Where(x => Unfold(x.Parameter.ParameterType).Any(t => !MayBeInjected(t)))
            .Select(x => $"{x.Service.FullName}: constructor takes {Show(x.Parameter.ParameterType)} {x.Parameter.Name}")];

        static bool MayBeInjected(Type type)
        {
            var assembly = type.Assembly.GetName().Name!;
            var space = type.Namespace ?? string.Empty;
            return (assembly.StartsWith("MatBiz.", StringComparison.Ordinal) && assembly != "MatBiz.Web")
                   || space == "System" || space.StartsWith("System.", StringComparison.Ordinal)
                   || space.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
                   || AllowedAspNetCore.Contains(assembly);
        }
    }

    // ---------------------------------------------------------------- pages

    /// <summary>No <c>PageModel</c> of <paramref name="assemblies"/> takes a <c>DbContext</c>, anything of EF Core or of a namespace <c>*.Data</c>/<c>*.Models</c>.</summary>
    public static IReadOnlyList<string> PageModelDependencies(IEnumerable<Assembly> assemblies) =>
        [.. TypesOf(assemblies)
            .Where(t => t.IsClass && typeof(PageModel).IsAssignableFrom(t))
            .SelectMany(t => t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).SelectMany(c => c.GetParameters()).Select(p => (Page: t, Parameter: p)))
            .Where(x => Unfold(x.Parameter.ParameterType).Any(t => IsDbContext(t) || LeakReason(t) is not null))
            .Select(x => $"{x.Page.FullName}: constructor takes {Show(x.Parameter.ParameterType)} {x.Parameter.Name}")];

    /// <summary>
    /// No <c>PageModel</c> of <paramref name="types"/> binds a property or a parameter of a handler to <c>page</c> without saying "from the query": Razor
    /// Pages has a route value of that name (the path of the page), it wins over <c>?page=2</c>, and the page shows its first page for ever.
    /// </summary>
    public static IReadOnlyList<string> BoundToTheRouteValuePage(IEnumerable<Type> types)
    {
        const BindingFlags members = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var pages = types.Where(t => t.IsClass && typeof(PageModel).IsAssignableFrom(t)).ToList();
        var properties = pages.SelectMany(t => t.GetProperties(members))
            .Where(p => p.GetCustomAttribute<BindPropertyAttribute>() is { } bound && IsPage(bound.Name ?? p.Name) && !SaysItsSource(p))
            .Select(p => $"{p.DeclaringType!.FullName}.{p.Name}: bound to the route value page");
        var parameters = pages.SelectMany(t => t.GetMethods(members).Where(m => m.Name.StartsWith("On", StringComparison.Ordinal)))
            .SelectMany(m => m.GetParameters().Where(p => IsPage(p.Name) && !SaysItsSource(p)).Select(p => $"{m.DeclaringType!.FullName}.{m.Name}: {p.Name} bound to the route value page"));
        return [.. properties, .. parameters];

        static bool IsPage(string? name) => string.Equals(name, "page", StringComparison.OrdinalIgnoreCase);

        static bool SaysItsSource(ICustomAttributeProvider member) =>
            member.GetCustomAttributes(inherit: true).OfType<IBindingSourceMetadata>().Any(a => a.BindingSource == BindingSource.Query || a.BindingSource == BindingSource.Form);
    }

    /// <summary>Every page (<c>.cshtml</c> beginning with <c>@page</c>) of <paramref name="projectFolder"/> lies under <c>Areas/&lt;id&gt;/Pages</c> or <c>Pages</c>.</summary>
    public static IReadOnlyList<string> PagesOutsideTheirFolders(string projectFolder) =>
        [.. Repo.SourceFiles(projectFolder, ".cshtml")
            .Where(f => File.ReadLines(f).FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))?.TrimStart().StartsWith("@page", StringComparison.Ordinal) == true)
            .Where(f => !PageFolderRegex().IsMatch(Path.GetRelativePath(projectFolder, f).Replace('\\', '/')))
            .Select(f => $"{Repo.Relative(f)}:1: a page outside Pages/ and Areas/<id>/Pages/")];

    /// <summary>No <c>.cshtml</c> below <paramref name="folders"/> has a <c>style</c> attribute or a <c>&lt;script&gt;</c> block with content (the security header forbids both).</summary>
    public static IReadOnlyList<string> InlineStylesAndScripts(IEnumerable<string> folders)
    {
        var violations = new List<string>();
        foreach (var file in folders.SelectMany(f => Repo.SourceFiles(f, ".cshtml")))
        {
            var text = File.ReadAllText(file);
            violations.AddRange(StyleRegex().Matches(text).Select(m => $"{Repo.Relative(file)}:{LineOf(text, m.Index)}: style attribute"));
            violations.AddRange(ScriptRegex().Matches(text)
                .Where(m => !string.IsNullOrWhiteSpace(m.Groups["body"].Value))
                .Select(m => $"{Repo.Relative(file)}:{LineOf(text, m.Index)}: <script> with content"));
        }

        return violations;
    }

    /// <summary>A <c>mat-alert--…</c> below <paramref name="folders"/> MatUi does not know: it draws such a banner as a mere information, whatever it says.</summary>
    public static IReadOnlyList<string> UnknownAlerts(IEnumerable<string> folders) =>
        [.. folders.SelectMany(f => Repo.SourceFiles(f, ".cshtml"))
            .SelectMany(f => UnknownAlerts(File.ReadAllText(f)).Select(a => $"{Repo.Relative(f)}:{a.Line}: mat-alert--{a.Name}"))];

    /// <summary>The unknown ones of a page; one whose name is worked out (<c>mat-alert--@tone</c>) is not looked at.</summary>
    public static IReadOnlyList<(int Line, string Name)> UnknownAlerts(string page) =>
        [.. AlertRegex().Matches(page).Where(m => m.Groups["name"].Value is not ("danger" or "info" or "success" or "warning")).Select(m => (LineOf(page, m.Index), m.Groups["name"].Value))];

    [GeneratedRegex("mat-alert--(?<name>[a-z]+)")]
    private static partial Regex AlertRegex();

    /// <summary>
    /// A page with <c>OnPost</c> and another <c>OnPost…</c> below <paramref name="folders"/> whose own form names neither a handler (<c>asp-page-handler=""</c> for <c>OnPost</c>) nor an
    /// <c>action</c>: once the other one answered with the page itself, its address has <c>?handler=…</c>, and the form's "Speichern" runs that one again.
    /// </summary>
    public static IReadOnlyList<string> FormsWithoutTheirHandler(IEnumerable<string> folders) =>
        [.. folders
            .SelectMany(f => Repo.SourceFiles(f, ".cshtml"))
            .Where(f => File.Exists(f + ".cs"))
            .SelectMany(f => FormsWithoutTheirHandler(File.ReadAllText(f), File.ReadAllText(f + ".cs")).Select(line => $"{Repo.Relative(f)}:{line}: a form without asp-page-handler beside other handlers"))];

    /// <summary>The lines of such forms in <paramref name="page"/> with the model <paramref name="model"/>; a form in which every button names its handler is none.</summary>
    public static IReadOnlyList<int> FormsWithoutTheirHandler(string page, string model)
    {
        var handlers = PostHandlerRegex().Matches(model).Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        if (!handlers.Contains(string.Empty) || handlers.Count < 2)
        {
            return [];
        }

        return [.. PostFormRegex().Matches(page)
            .Where(m => !FormTargetRegex().IsMatch(m.Groups["tag"].Value))
            .Where(m =>
            {
                var buttons = SubmitRegex().Matches(m.Groups["body"].Value).Select(b => b.Value).ToList();
                return buttons.Count == 0 || buttons.Any(b => !b.Contains("asp-page-handler=", StringComparison.Ordinal));
            })
            .Select(m => LineOf(page, m.Index))];
    }

    /// <summary>
    /// A form for <c>OnPost</c> (<c>asp-page-handler=""</c>) below <paramref name="folders"/> that leaves out what the page reads from its address: without <c>asp-route-…</c> it posts to
    /// the page alone, and whoever has to sign in in between comes back to an empty one.
    /// </summary>
    public static IReadOnlyList<string> FormsWithoutTheirRecord(IEnumerable<string> folders) =>
        [.. folders
            .SelectMany(f => Repo.SourceFiles(f, ".cshtml"))
            .Where(f => File.Exists(f + ".cs"))
            .SelectMany(f => FormsWithoutTheirRecord(File.ReadAllText(f), File.ReadAllText(f + ".cs")).Select(m => $"{Repo.Relative(f)}:{m.Line}: a form without asp-route-{m.Key}"))];

    /// <summary>
    /// The lines of such forms in <paramref name="page"/> with the key they lack: every id, number or text the model <paramref name="model"/> binds with <c>SupportsGet</c>, but the way on
    /// after the page (<c>ReturnUrl</c>), which is no record.
    /// </summary>
    public static IReadOnlyList<(int Line, string Key)> FormsWithoutTheirRecord(string page, string model)
    {
        var keys = AddressKeyRegex().Matches(model)
            .Select(m => (BoundNameRegex().Match(m.Groups["args"].Value) is { Success: true } named ? named.Groups["name"].Value : m.Groups["name"].Value).ToLowerInvariant())
            .Where(k => k != "returnurl")
            .ToList();
        return [.. PostFormRegex().Matches(page)
            .Where(m => m.Groups["tag"].Value.Contains("asp-page-handler=\"\"", StringComparison.Ordinal))
            .SelectMany(m => keys.Where(k => !m.Groups["tag"].Value.Contains($"asp-route-{k}=", StringComparison.Ordinal)).Select(k => (LineOf(page, m.Index), k)))];
    }

    // ---------------------------------------------------------------- texts

    /// <summary>Every text of the MatBiz assemblies that carry texts (MatBiz.Web, the host, and any other with <c>Resources/Texts</c>).</summary>
    public static IReadOnlyList<TextCatalog.Entry> TextEntries(IEnumerable<Assembly> assemblies) => [.. assemblies.SelectMany(TextCatalog.Entries)];

    /// <summary>Every key is in every file of its name in every language of <paramref name="languages"/>, and there are no files of other languages.</summary>
    public static IReadOnlyList<string> MissingLanguages(IEnumerable<TextCatalog.Entry> entries, IReadOnlyList<string> languages)
    {
        var list = entries.ToList();
        var violations = list
            .Where(e => !languages.Contains(e.Language))
            .Select(e => TextFile(e.Assembly, e.File, e.Language))
            .Distinct()
            .Select(f => $"{f}: not a language of {string.Join(", ", languages)}")
            .ToList();
        violations.AddRange(list
            .GroupBy(e => (Assembly: Layers.Name(e.Assembly), e.File, e.Key))
            .SelectMany(g => languages
                .Where(language => g.All(e => e.Language != language))
                .Select(language => $"{TextFile(g.First().Assembly, g.Key.File, language)}: \"{g.Key.Key}\" is missing")));
        return violations;
    }

    /// <summary>A text has the same placeholders (<c>{0}</c>, <c>{1}</c>) in every language.</summary>
    public static IReadOnlyList<string> PlaceholderMismatches(IEnumerable<TextCatalog.Entry> entries) =>
        [.. entries
            .GroupBy(e => (Assembly: Layers.Name(e.Assembly), e.File, e.Key))
            .Where(g => g.Select(e => Placeholders(e.Text)).Distinct().Count() > 1)
            .Select(g => $"{TextFile(g.First().Assembly, g.Key.File, "*")}: \"{g.Key.Key}\" has " +
                         string.Join(", ", g.OrderBy(e => e.Language, StringComparer.Ordinal).Select(e => $"{e.Language} [{Placeholders(e.Text)}]")))];

    /// <summary>A key lives in one file (of one assembly) only.</summary>
    public static IReadOnlyList<string> KeysInSeveralFiles(IEnumerable<TextCatalog.Entry> entries) =>
        [.. entries
            .GroupBy(e => e.Key)
            .Select(g => (g.Key, Files: g.Select(e => TextFile(e.Assembly, e.File, "*")).Distinct().ToList()))
            .Where(x => x.Files.Count > 1)
            .Select(x => $"\"{x.Key}\" is in {string.Join(" and ", x.Files)}")];

    /// <summary>A key starts with the name of its file and a dot (<c>sample.Title</c> in <c>sample.*.json</c>).</summary>
    public static IReadOnlyList<string> KeysOutsideTheirFile(IEnumerable<TextCatalog.Entry> entries) =>
        [.. entries
            .Where(e => !e.Key.StartsWith(e.File + ".", StringComparison.Ordinal))
            .Select(e => $"{TextFile(e.Assembly, e.File, e.Language)}: \"{e.Key}\" does not start with \"{e.File}.\"")];

    /// <summary>No text is empty or only its key.</summary>
    public static IReadOnlyList<string> EmptyTexts(IEnumerable<TextCatalog.Entry> entries) =>
        [.. entries
            .Where(e => string.IsNullOrWhiteSpace(e.Text) || string.Equals(e.Text.Trim(), e.Key, StringComparison.Ordinal))
            .Select(e => $"{TextFile(e.Assembly, e.File, e.Language)}: \"{e.Key}\" is empty or only its key")];

    /// <summary>
    /// The keys <paramref name="files"/> ask for are in <paramref name="catalogKeys"/>: <c>L["…"]</c>, <c>Text.T("…")</c>, <c>Text.In(…, "…")</c>,
    /// and every string <c>"&lt;file&gt;.&lt;Part&gt;…"</c> whose first part is one of <paramref name="textFiles"/> and whose second part begins
    /// upper case (<c>"sample.Note.First.Title"</c>, not <c>"host.docker.internal"</c>). A key ending in a dot is the start of a key made at
    /// run time; those have a test with their values. Comment lines do not count.
    /// </summary>
    public static IReadOnlyList<string> KeysMissingFromCatalog(IEnumerable<string> files, IReadOnlySet<string> catalogKeys, IEnumerable<string> textFiles)
    {
        var names = string.Join('|', textFiles.Distinct().Select(Regex.Escape));
        var patterns = new List<Regex> { LocalizerRegex(), TextTRegex(), TextInRegex() };
        if (names.Length > 0)
        {
            patterns.Add(new Regex($"\"(?<key>(?:{names})\\.[A-Z][A-Za-z0-9_]*(?:\\.[A-Za-z0-9_]+)*)\"", RegexOptions.CultureInvariant));
        }

        return [.. files
            .SelectMany(Lines)
            .Where(l => !IsCommentLine(l.Text))
            .SelectMany(l => patterns.SelectMany(p => p.Matches(l.Text)).Select(m => (l.Where, Key: m.Groups["key"].Value)))
            .Where(x => !x.Key.EndsWith('.') && !catalogKeys.Contains(x.Key))
            .Distinct()
            .Select(x => $"{x.Where}: \"{x.Key}\" is not in the catalogue")];
    }

    /// <summary>No string or character literal in the <c>.cs</c> files <paramref name="files"/> holds an umlaut or ß (comments do not count): German belongs in the catalogue.</summary>
    public static IReadOnlyList<string> GermanInCode(IEnumerable<string> files) =>
        [.. files.SelectMany(f => Literals(File.ReadAllText(f))
            .Where(l => UmlautRegex().IsMatch(l.Text))
            .Select(l => $"{Repo.Relative(f)}:{l.Line}: \"{l.Text}\""))];

    /// <summary>The string and character literals of C# source with the line they start on; comments are skipped.</summary>
    public static IEnumerable<(int Line, string Text)> Literals(string source)
    {
        var n = source.Length;
        var line = 1;
        var i = 0;
        while (i < n)
        {
            var c = source[i];
            if (c == '\n')
            {
                line++;
                i++;
            }
            else if (c == '/' && i + 1 < n && source[i + 1] == '/')
            {
                while (i < n && source[i] != '\n')
                {
                    i++;
                }
            }
            else if (c == '/' && i + 1 < n && source[i + 1] == '*')
            {
                var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? n : end + 2;
                line += Count(source, i, end);
                i = end;
            }
            else if (c == '\'')
            {
                var start = ++i;
                while (i < n && source[i] != '\'' && source[i] != '\n')
                {
                    i += source[i] == '\\' ? 2 : 1;
                }

                yield return (line, source[start..Math.Min(i, n)]);
                i++;
            }
            else if (c == '"')
            {
                var verbatim = false;
                for (var p = i - 1; p >= 0 && source[p] is '@' or '$'; p--)
                {
                    verbatim |= source[p] == '@';
                }

                var quotes = 0;
                while (i + quotes < n && source[i + quotes] == '"')
                {
                    quotes++;
                }

                var startLine = line;
                string body;
                if (quotes >= 3)
                {
                    var close = source.IndexOf(new string('"', quotes), i + quotes, StringComparison.Ordinal);
                    close = close < 0 ? n : close;
                    body = source[(i + quotes)..close];
                    line += Count(source, i, close);
                    i = close + quotes;
                }
                else if (quotes == 2)
                {
                    body = string.Empty;
                    i += 2;
                }
                else if (verbatim)
                {
                    var start = ++i;
                    while (i < n && !(source[i] == '"' && (i + 1 >= n || source[i + 1] != '"')))
                    {
                        i += source[i] == '"' ? 2 : 1;
                    }

                    body = source[start..Math.Min(i, n)];
                    line += Count(source, start, Math.Min(i, n));
                    i++;
                }
                else
                {
                    var start = ++i;
                    while (i < n && source[i] != '"' && source[i] != '\n')
                    {
                        i += source[i] == '\\' ? 2 : 1;
                    }

                    body = source[start..Math.Min(i, n)];
                    i++;
                }

                yield return (startLine, body);
            }
            else
            {
                i++;
            }
        }

        static int Count(string text, int from, int to) => text.AsSpan(from, Math.Min(to, text.Length) - from).Count('\n');
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>A type and every type inside it: element types of arrays and references, generic arguments (<c>Task&lt;List&lt;X&gt;&gt;</c> → Task, List, X).</summary>
    public static IEnumerable<Type> Unfold(Type type)
    {
        if (type.HasElementType)
        {
            foreach (var inner in Unfold(type.GetElementType()!))
            {
                yield return inner;
            }

            yield break;
        }

        if (type.IsGenericParameter)
        {
            yield break;
        }

        yield return type;
        if (type.IsGenericType)
        {
            foreach (var inner in type.GetGenericArguments().SelectMany(Unfold))
            {
                yield return inner;
            }
        }
    }

    /// <summary>Whether <paramref name="type"/> derives from EF Core's <c>DbContext</c>.</summary>
    public static bool IsDbContext(Type type) => BaseTypes(type).Any(b => b.FullName == DbContextName);

    /// <summary>Whether <paramref name="type"/> is a migration or a model snapshot of EF Core.</summary>
    public static bool IsMigration(Type type) => BaseTypes(type).Any(b => MigrationNames.Contains(b.FullName));

    /// <summary>Whether <paramref name="space"/> is a MatBiz namespace of data: one with a part <c>Data</c> or <c>Models</c> (<c>MatBiz.Sample.Data</c>).</summary>
    public static bool IsDataNamespace(string? space) => space is not null && space.StartsWith("MatBiz.", StringComparison.Ordinal) && (HasSegment(space, "Data") || HasSegment(space, "Models"));

    /// <summary>A short readable name: <c>Task&lt;IQueryable&lt;SampleNoteDto&gt;&gt;</c>.</summary>
    public static string Show(Type type)
    {
        if (type.HasElementType)
        {
            return Show(type.GetElementType()!) + (type.IsArray ? "[]" : type.IsByRef ? "&" : "*");
        }

        if (!type.IsGenericType)
        {
            return type.Name;
        }

        var name = type.Name;
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        return (tick < 0 ? name : name[..tick]) + "<" + string.Join(", ", type.GetGenericArguments().Select(Show)) + ">";
    }

    private static string? LeakReason(Type type)
    {
        var space = type.Namespace ?? string.Empty;
        return typeof(IQueryable).IsAssignableFrom(type) ? "a queryable"
            : typeof(Expression).IsAssignableFrom(type) ? "an expression"
            : space.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ? "EF Core"
            : IsDataNamespace(space) ? "data of a module"
            : null;
    }

    private static IEnumerable<Type> BaseTypes(Type type)
    {
        for (var t = type.BaseType; t is not null; t = t.BaseType)
        {
            yield return t;
        }
    }

    private static bool HasSegment(string? space, string segment) =>
        space is not null && space.Split('.').Skip(1).Contains(segment, StringComparer.Ordinal);

    private static bool IsMatBiz(string name) => name == "MatBiz" || name.StartsWith("MatBiz.", StringComparison.Ordinal);

    private static bool IsFramework(string name) =>
        name is "System" or "netstandard" or "mscorlib" || name.StartsWith("System.", StringComparison.Ordinal);

    private static IEnumerable<string> References(Assembly assembly) => assembly.GetReferencedAssemblies().Select(a => a.Name!).Order(StringComparer.Ordinal);

    /// <summary>The types an assembly uses from others, as its metadata lists them (<c>TypeReferences</c>), nested ones under their outer namespace.</summary>
    private static IEnumerable<(string Namespace, string FullName)> TypeReferences(Assembly assembly)
    {
        using var stream = File.OpenRead(assembly.Location);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var result = new List<(string, string)>();
        foreach (var handle in reader.TypeReferences)
        {
            var reference = reader.GetTypeReference(handle);
            var name = reader.GetString(reference.Name);
            var outer = reference;
            while (outer.Namespace.IsNil && outer.ResolutionScope.Kind == HandleKind.TypeReference)
            {
                outer = reader.GetTypeReference((TypeReferenceHandle)outer.ResolutionScope);
                name = reader.GetString(outer.Name) + "+" + name;
            }

            var space = reader.GetString(outer.Namespace);
            result.Add((space, space.Length == 0 ? name : space + "." + name));
        }

        return result.Distinct().OrderBy(r => r.Item2, StringComparer.Ordinal);
    }

    /// <summary>The project, package and framework references of a project file, each with <c>path:line</c>.</summary>
    public static IEnumerable<(string Kind, string Include, string Where)> ProjectItems(string projectFile)
    {
        var project = XDocument.Load(projectFile, LoadOptions.SetLineInfo);
        return [.. project.Descendants()
            .Where(e => e.Name.LocalName is "ProjectReference" or "PackageReference" or "FrameworkReference" && e.Attribute("Include") is not null)
            .Select(e => (e.Name.LocalName, (string)e.Attribute("Include")!, $"{Repo.Relative(projectFile)}:{((IXmlLineInfo)e).LineNumber}"))];
    }

    /// <summary><c>..\MatBiz.Domain\MatBiz.Domain.csproj</c> → <c>MatBiz.Domain</c>.</summary>
    private static string ProjectName(string include) => Path.GetFileNameWithoutExtension(include.Replace('\\', '/'));

    private static IEnumerable<(string Where, string Text)> Lines(string file) =>
        File.ReadLines(file).Select((text, i) => ($"{Repo.Relative(file)}:{i + 1}", text));

    private static bool IsCommentLine(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith('*') || trimmed.StartsWith("/*", StringComparison.Ordinal)
               || trimmed.StartsWith("@*", StringComparison.Ordinal);
    }

    private static int LineOf(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;

    private static string Placeholders(string text) =>
        string.Join(",", PlaceholderRegex().Matches(text).Select(m => "{" + m.Groups["index"].Value + "}").Distinct().Order(StringComparer.Ordinal));

    /// <summary><c>src/MatBiz.Web/Resources/Texts/sample.en.json</c> for the texts of an assembly.</summary>
    private static string TextFile(Assembly assembly, string file, string language)
    {
        var name = Layers.Name(assembly);
        var folder = Repo.ProjectFolder(name) is { } project ? Repo.Relative(project) : name;
        var builder = new StringBuilder(folder).Append("/Resources/Texts/").Append(file);
        if (language.Length > 0)
        {
            builder.Append('.').Append(language);
        }

        return builder.Append(".json").ToString();
    }

    [GeneratedRegex(@"\b(HttpContext|IHttpContextAccessor|HttpRequest|HttpResponse)\b(?!Exception)")]
    private static partial Regex RequestRegex();

    [GeneratedRegex(@"^(Pages/|Areas/[^/]+/Pages/)")]
    private static partial Regex PageFolderRegex();

    [GeneratedRegex(@"(?<![\w-])style\s*=\s*[""']", RegexOptions.IgnoreCase)]
    private static partial Regex StyleRegex();

    [GeneratedRegex(@"<script\b[^>]*>(?<body>.*?)</script\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ScriptRegex();

    [GeneratedRegex(@"\bOnPost(?<name>\w*?)(Async)?\(")]
    private static partial Regex PostHandlerRegex();

    [GeneratedRegex(@"<form\b(?<tag>[^>]*\bmethod=""post""[^>]*)>(?<body>.*?)</form\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex PostFormRegex();

    [GeneratedRegex(@"\[BindProperty\((?<args>[^)]*\bSupportsGet = true[^)]*)\)\]\s*(?:\[[^\]]*\]\s*)*public (?:Guid|long|int|string)\?? (?<name>\w+)")]
    private static partial Regex AddressKeyRegex();

    [GeneratedRegex(@"\bName = ""(?<name>[^""]+)""")]
    private static partial Regex BoundNameRegex();

    [GeneratedRegex(@"\b(asp-page-handler|asp-page|action)=")]
    private static partial Regex FormTargetRegex();

    [GeneratedRegex(@"<mat-buttons\b[^>]*>|<button\b(?![^>]*type=""button"")[^>]*>")]
    private static partial Regex SubmitRegex();

    [GeneratedRegex(@"\bL\[\s*""(?<key>[^""]+)""")]
    private static partial Regex LocalizerRegex();

    [GeneratedRegex(@"\bText\.T\(\s*""(?<key>[^""]+)""")]
    private static partial Regex TextTRegex();

    [GeneratedRegex(@"\bText\.In\([^,\n]*,\s*""(?<key>[^""]+)""")]
    private static partial Regex TextInRegex();

    [GeneratedRegex(@"\{(?<index>\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex("[äöüÄÖÜß]")]
    private static partial Regex UmlautRegex();

    // the arguments up to the closing parenthesis of the call: IgnoreQueryFilters(), IgnoreQueryFilters([BizDbContext.SoftDeleteFilter])
    [GeneratedRegex(@"\bIgnoreQueryFilters\s*\((?<names>[^)]*)(?<close>\))?")]
    private static partial Regex IgnoreQueryFiltersRegex();
}
