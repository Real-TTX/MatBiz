using MatBiz.Contracts.Mail;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// A mail template a module declares in its manifest (<see cref="MailTemplateBuilder.MailTemplate"/>): its key, its name, the placeholders it
/// may use and the text keys of its default subject and text in the catalogue. A company overrides subject and text per language.
/// </summary>
/// <param name="Key">The key, with the prefix of the module (<c>invoicing.invoice</c>).</param>
/// <param name="Module">The module that declared it.</param>
/// <param name="NameKey">The text key of its name.</param>
/// <param name="Placeholders">What it may use, with the value of the preview.</param>
/// <param name="DefaultSubjectKey">The text key of the default subject.</param>
/// <param name="DefaultBodyKey">The text key of the default text.</param>
public sealed record MailTemplateDefinition(
    string Key,
    string Module,
    string NameKey,
    IReadOnlyList<MailPlaceholderDto> Placeholders,
    string DefaultSubjectKey,
    string DefaultBodyKey);

/// <summary>The declaration of mail templates in a manifest (K-20, through <see cref="ModuleBuilder.Add{T}"/>).</summary>
public static class MailTemplateBuilder
{
    /// <summary>
    /// A mail template of the module: <paramref name="key"/> with the module's prefix, its name, the placeholders as name and example
    /// (<c>("Number", "RE-2026-0042")</c>) and the text keys of the default subject and text.
    /// </summary>
    public static ModuleBuilder MailTemplate(
        this ModuleBuilder module,
        string key,
        string nameKey,
        IEnumerable<(string Name, string Example)> placeholders,
        string defaultSubjectKey,
        string defaultBodyKey)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(placeholders);
        return module.Add(new MailTemplateDefinition(
            key,
            module.ModuleId,
            nameKey,
            [.. placeholders.Select(p => new MailPlaceholderDto(p.Name, p.Example))],
            defaultSubjectKey,
            defaultBodyKey));
    }
}

/// <summary>Where the templates come from (extension point; the tests put their own in): those of the kernel and of the modules that are on in the company.</summary>
public interface IMailTemplateSource
{
    /// <summary>The templates in the actor's company; those of a module that is off do not appear.</summary>
    IEnumerable<MailTemplateDefinition> Templates { get; }
}

/// <summary><see cref="IMailTemplateSource"/> from the register of the modules (K-05).</summary>
internal sealed class ModuleMailTemplateSource(IModules modules, IBizHost host) : IMailTemplateSource
{
    public IEnumerable<MailTemplateDefinition> Templates => modules.Contributions<MailTemplateDefinition>(host.Actor.CompanyId);
}
