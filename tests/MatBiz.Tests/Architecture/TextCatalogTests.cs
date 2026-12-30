using System.Text.RegularExpressions;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Texts;

namespace MatBiz.Tests.Architecture;

/// <summary>
/// The text catalogue (F-02: <c>Resources/Texts/&lt;file&gt;.&lt;language&gt;.json</c> of MatBiz.Web and the host, flat keys that begin with
/// the name of their file): complete in German and English, one place per key, and every key the code asks for is there.
/// </summary>
public sealed class TextCatalogTests
{
    private static readonly IReadOnlyList<TextCatalog.Entry> Entries = ArchitectureRules.TextEntries(Layers.All);

    [Fact]
    public void Every_key_has_german_and_english() => Expect.None(ArchitectureRules.MissingLanguages(Entries, BizLanguages.Codes));

    [Fact]
    public void Placeholders_are_the_same_in_both_languages() => Expect.None(ArchitectureRules.PlaceholderMismatches(Entries));

    [Fact]
    public void Every_key_lives_in_one_file() => Expect.None(ArchitectureRules.KeysInSeveralFiles(Entries));

    [Fact]
    public void A_key_starts_with_the_name_of_its_file() => Expect.None(ArchitectureRules.KeysOutsideTheirFile(Entries));

    [Fact]
    public void No_text_is_empty_or_only_the_key() => Expect.None(ArchitectureRules.EmptyTexts(Entries));

    [Fact]
    public void Every_key_of_the_code_is_in_the_catalog() =>
        Expect.None(ArchitectureRules.KeysMissingFromCatalog(
            Repo.SourceFiles(Repo.Src, ".cs", ".cshtml"),
            Entries.Select(e => e.Key).ToHashSet(StringComparer.Ordinal),
            Entries.Select(e => e.File)));

    /// <summary>
    /// The copy of MatPlatform (<c>src/MatBiz/MatPlatform/</c>) is exempt: it stays byte for byte as released (guarded by
    /// <c>The_copy_of_MatPlatform_is_untouched</c>) and carries its own German texts. So is demo data (<c>src/MatBiz.Kernel/Demo/</c> and every
    /// seeder <c>*Demo.cs</c> of a module): the names, streets and stock locations of the invented company are data, not texts of the interface.
    /// </summary>
    [Fact]
    public void No_german_sentence_hides_in_the_code() =>
        Expect.None(ArchitectureRules.GermanInCode(Repo.SourceFiles(Repo.Src, ".cs")
            .Where(f => !Repo.Relative(f).Contains("/Resources/", StringComparison.Ordinal))
            .Where(f => !Repo.Relative(f).StartsWith("src/MatBiz/MatPlatform/", StringComparison.Ordinal))
            .Where(f => !Repo.Relative(f).StartsWith("src/MatBiz.Kernel/Demo/", StringComparison.Ordinal))
            .Where(f => !f.EndsWith("Demo.cs", StringComparison.Ordinal))));

    [Fact]
    public void The_texts_are_found()
    {
        Assert.Contains(Entries, e => e is { File: "sample", Language: "de", Key: "sample.Title" });
        Assert.Contains(Entries, e => e is { File: "host", Language: "en", Key: "host.Shell.SkipToContent" });
    }

    /// <summary>The interface says "du"; "Sie" stands only on printed documents and in mails to customers, which are no part of these files.</summary>
    [Theory]
    [InlineData("staff")]
    [InlineData("mail")]
    public void The_german_texts_say_du(string file)
    {
        var formal = new Regex(@"\b(Sie sind|Legen Sie|Tragen Sie|Pr\u00fcfen Sie|tragen Sie|erfassen Sie|Damit Sie|Ihrem|Ihre Abwesenheit|Ihr Konto|Ihnen)\b");
        var texts = Entries.Where(e => e.File == file && e.Language == "de").ToList();
        Assert.NotEmpty(texts);
        Expect.None([.. texts.Where(e => formal.IsMatch(e.Text)).Select(e => e.Key + ": " + e.Text)]);
    }

    /// <summary>A pill says "Aktiv", not "aktiv", whatever page it is on.</summary>
    [Fact]
    public void The_words_in_pills_are_capitalised()
    {
        var keys = Repo.SourceFiles(Repo.Src, ".cshtml")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "class=\"mat-pill[^\\n]*?>@\\(?L\\[([^\\n]*?)\\]"))
            .SelectMany(m => Regex.Matches(m.Groups[1].Value, "\"([a-z]+\\.[A-Za-z.]+)\"(\\s*\\+)?"))
            .Select(m => (Key: m.Groups[1].Value, IsPrefix: m.Groups[2].Success))
            .Distinct()
            .ToList();
        Assert.Contains(("automation.Run.", true), keys);
        Expect.None([.. Entries
            .Where(e => char.IsLower(e.Text[0]) && keys.Any(k => k.IsPrefix ? e.Key.StartsWith(k.Key, StringComparison.Ordinal) : e.Key == k.Key))
            .Select(e => e.Language + " " + e.Key + ": " + e.Text)]);
    }

    /// <summary>The class of a tax rate has one name, on the page of an item as on the printed document.</summary>
    [Fact]
    public void The_zero_rate_has_one_name()
    {
        foreach (var language in BizLanguages.Codes)
        {
            Assert.Equal(TaxTexts.Get(TaxTexts.ClassName(TaxRateClasses.Zero), language), Text.In(language, "items.RateClass.zero"));
        }

        Assert.Equal("Nullsatz", Text.In("de", "items.RateClass.zero"));
    }

    // Keys made at run time ("sample.Kind." + kind) escape the search above; a family of them gets a [Theory] here with every value,
    // like Keys_built_at_run_time_exist in MatDo. The sample module builds none yet.
}
