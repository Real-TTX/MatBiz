using System.Reflection;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;

namespace MatBiz.Tests.Architecture;

/// <summary>One voice for every page: German says "du", a role has one name, a kind of record has a name for people, an icon means one thing in the menu.</summary>
public sealed partial class WordingTests
{
    private static readonly IReadOnlyList<TextCatalog.Entry> German = [.. ArchitectureRules.TextEntries(Layers.All).Where(e => e.Language == "de")];

    private static readonly HashSet<string> Keys = [.. German.Select(e => e.Key)];

    /// <summary>
    /// The files that do not speak to the person at the screen or are not there yet: <c>doc</c> is the paper for a customer, <c>staff</c> says "Sie"
    /// until package R-03 is in.
    /// </summary>
    private static readonly HashSet<string> NotSpokenToYou = ["doc", "staff"];

    /// <summary>
    /// Icons two entries of the menu share today; the first package that touches such a module takes one out here (an entry that is no longer needed
    /// does no harm). <c>file-text</c>: documents and the sample's notes, which exist in development only.
    /// </summary>
    private static readonly HashSet<string> SharedIcons = ["users", "calendar", "file-text"];

    [Fact]
    public void German_says_du() =>
        Expect.None(German.Where(e => !NotSpokenToYou.Contains(e.File) && FormalRegex().IsMatch(e.Text)).Select(e => $"{e.Key}: {e.Text}"));

    [Fact]
    public void The_role_is_called_Administrator() =>
        Expect.None(German.Where(e => ManagerRegex().IsMatch(e.Text)).Select(e => $"{e.Key}: {e.Text}"));

    [Fact]
    public void Every_child_of_a_record_has_a_name_in_its_history()
    {
        var children = Layers.KernelAndModules.SelectMany(a => a.GetTypes()).Where(t => t.IsClass && !t.IsAbstract && typeof(IAuditChild).IsAssignableFrom(t)).ToList();
        Assert.NotEmpty(children);
        Expect.None(children.Select(RecordTypeOf).Where(type => !Keys.Contains("audit.Record." + type)).Select(type => $"\"audit.Record.{type}\" is missing"));
    }

    [Fact]
    public void Every_kind_of_record_has_a_plural_for_the_search() =>
        Expect.None(Manifests()
            .SelectMany(m => m.Of<RecordTypeDefinition>())
            .Where(d => !Keys.Contains("search.Group." + d.Type))
            .Select(d => $"\"search.Group.{d.Type}\" is missing"));

    [Fact]
    public void An_icon_means_one_thing_in_the_menu()
    {
        var entries = ShellServices.Entries.Select(e => (Entry: e.TitleKey, e.Icon))
            .Concat(Manifests().SelectMany(m => m.Of<MenuEntry>()).Where(e => e.Icon is not null).Select(e => (Entry: e.TitleKey, Icon: e.Icon!)));
        Expect.None(entries.GroupBy(e => e.Icon, StringComparer.Ordinal)
            .Where(g => g.Count() > 1 && !SharedIcons.Contains(g.Key))
            .Select(g => $"\"{g.Key}\": {string.Join(", ", g.Select(e => e.Entry))}"));
    }

    [Theory]
    [InlineData("Tragen Sie unten einen Server ein.", true)]
    [InlineData("Daf\u00fcr fehlt Ihnen das Recht.", true)]
    [InlineData("Der Tag beginnt nach Ihrer Zeitzone.", true)]
    [InlineData("Sie bestimmt, welcher Tag heute ist.", false)]
    [InlineData("Lade die Person ein: Sie bekommt einen Link.", false)]
    [InlineData("Die Daten bleiben. Sie werden nie gel\u00f6scht.", false)]
    [InlineData("Trage unten einen Server ein.", false)]
    public void The_formal_address_is_recognized(string text, bool formal) => Assert.Equal(formal, FormalRegex().IsMatch(text));

    private static IEnumerable<ModuleManifest> Manifests() => ArchitectureRules.ModulesOf(Layers.Modules).Select(ModuleManifest.Describe);

    /// <summary>As <c>BizDbContext.RecordType</c> names it; the schema of a module is its id, the last part of the assembly's name.</summary>
    private static string RecordTypeOf(Type type) =>
        type.GetCustomAttribute<RecordTypeAttribute>()?.Name
        ?? type.Assembly.GetName().Name!.Split('.')[^1].ToLowerInvariant() + "." + char.ToLowerInvariant(type.Name[0]) + type.Name[1..];

    /// <summary>"Sie", "Ihnen", "Ihr…" inside a sentence; at its start (also after a colon) they may mean "they" or "their".</summary>
    [GeneratedRegex(@"[\p{L}\d,;)\u201c] (Sie|Ihnen|Ihr(e[mnrs]?)?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex FormalRegex();

    [GeneratedRegex(@"\bVerwalter(s|n|in|innen)?\b", RegexOptions.CultureInvariant)]
    private static partial Regex ManagerRegex();
}
