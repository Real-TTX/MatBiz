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

    // Keys made at run time ("sample.Kind." + kind) escape the search above; a family of them gets a [Theory] here with every value,
    // like Keys_built_at_run_time_exist in MatDo. The sample module builds none yet.
}
