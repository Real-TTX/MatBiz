using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;

namespace MatBiz.Tests.Editions;

/// <summary>The files of the industries (K-06): format and check, without a database.</summary>
public sealed class EditionFileTests
{
    static EditionFileTests()
    {
        TextCatalog.AddSource(typeof(EditionsFactory).Assembly);
    }

    [Fact]
    public void Every_edition_file_is_valid()
    {
        // every file of the kernel (the development ones included) and the valid files of the tests
        var files = EditionCatalog.Embedded(development: true).Select(s => (s.Name, s.Json))
            .Concat(EditionsFactory.Files().Where(f => f.Name != "broken.json"))
            .ToList();
        Assert.Contains(files, f => f.Name == "muster.json");
        Assert.Contains(files, f => f.Name == "probe.json");

        var problems = files.SelectMany(f => EditionRules.Problems(EditionFile.Read(f.Name, f.Json), EditionKnown.Catalog)).ToList();
        Assert.Empty(problems);

        // the broken file of the tests: an unknown section, no texts, a key the catalogue does not have
        var broken = EditionsFactory.Files().Single(f => f.Name == "broken.json");
        var said = EditionRules.Problems(EditionFile.Read(broken.Name, broken.Json), EditionKnown.Catalog);
        Assert.Contains(said, p => p.Contains("the section 'colors' is unknown", StringComparison.Ordinal));
        Assert.Contains(said, p => p.Contains("the text 'editions.broken.Name' is missing in 'de'", StringComparison.Ordinal));
        Assert.Contains(said, p => p.Contains("the text 'editions.broken.Text' is missing in 'en'", StringComparison.Ordinal));
        Assert.Contains(said, p => p.Contains("the term 'nothing.Here' in 'de' is no key of the text catalogue", StringComparison.Ordinal));
    }

    [Fact]
    public void The_head_the_terms_and_the_order_of_the_areas_are_read()
    {
        var probe = EditionsFactory.Files().Single(f => f.Name == "probe.json");
        var file = EditionFile.Read(probe.Name, probe.Json);

        Assert.Equal(("probe", 3, "store", 1, "probeco"), (file.Id, file.Version, file.Icon, file.Order, file.Sample));
        Assert.Equal(["till", "shop", "nothere"], file.Modules.On);
        Assert.Equal(["bonus"], file.Modules.Recommended);
        Assert.Equal("Kassenbons", file.Term("numbers.Title", "de"));
        Assert.Equal("Receipts", file.Term("numbers.Title", "en"));
        Assert.Equal([ModuleArea.Finance, ModuleArea.Sales, ModuleArea.Goods, ModuleArea.Operations], file.AreaOrder);
        Assert.Equal(["modules", "terms", "menu", "lookups", "fields", "settings", "numbers", "home", "tax"], file.Sections.Select(s => s.Key));
    }

    [Theory]
    [InlineData("""{ "id": "x1", "version": 0, "icon": "store" }""", "the version must be a whole number from 1")]
    [InlineData("""{ "id": "Bad-Id", "version": 1 }""", "the id must be a lower case letter")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "areaOrder": ["sales", "goods", "finance"] } }""", "must name each of the four areas once")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "areaOrder": ["sales", "goods", "finance", "sales"] } }""", "must name each of the four areas once")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "hide": ["a.b"] } }""", "'menu.hide' is unknown (known: areaOrder, without, first, move)")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "without": ["a.b"] } }""", "'menu.without' must be an object")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "without": { "Stock!": ["a.b"] } } }""", "'menu.without' names 'Stock!', which is no id of a module")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "without": { "stock": "a.b" } } }""", "'menu.without.stock' must be a list of text keys")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "without": { "stock": [1] } } }""", "'menu.without.stock' names '1', which is no key of the text catalogue")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "first": "a.b" } }""", "'menu.first' must be a list of text keys")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "move": ["a.b"] } }""", "'menu.move' must be an object")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "move": { "cellar": [] } } }""", "'menu.move' names 'cellar', which is no area")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "move": { "operations": "a.b" } } }""", "'menu.move.operations' must be a list of text keys")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "move": { "operations": [1] } } }""", "'menu.move.operations' names '1', which is no key of the text catalogue")]
    [InlineData("""{ "id": "x1", "version": 1, "menu": { "first": [1] } }""", "'menu.first' names '1', which is no key of the text catalogue")]
    [InlineData("""{ "id": "x1", "version": 1, "modules": { "off": ["contacts"] } }""", "'modules.off' is unknown")]
    [InlineData("""{ "id": "x1", "version": 1, "terms": { "fr": { "numbers.Title": "x" } } }""", "'terms.fr' is no language")]
    [InlineData("""{ "id": "x1", "version": 1, "fields": [ { "record": "a.b", "key": "k", "type": "Select", "label": "K" } ] }""", "'fields[0].lookup' must name the value list")]
    [InlineData("""{ "id": "x1", "version": 1, "fields": [ { "record": "a.b", "key": "k", "type": "Colour", "label": "K" } ] }""", "'fields[0].type' must be one of")]
    [InlineData("""{ "id": "x1", "version": 1, "lookups": { "custom.ship": { "values": [ { "key": "Bad Key", "label": "X" } ] } } }""", "has no valid 'key'")]
    [InlineData("""{ "id": "x1", "version": 1, "settings": { "nodot": 1 } }""", "'settings.nodot' must be '<module>.<key>'")]
    [InlineData("""{ "id": "x1", "version": 1, "modules": {} , "modules": {} }""", "the section 'modules' is there 2 times")]
    [InlineData("not json", "the file is no valid JSON")]
    public void A_wrong_file_says_what_is_wrong(string json, string problem)
    {
        var said = EditionRules.Problems(EditionFile.Read("x1.json", json), new EditionKnown((_, _) => true));
        Assert.Contains(said, p => p.Contains(problem, StringComparison.Ordinal));
    }

    /// <summary>The keys the page and the service build at run time: a title per section, a word per kind of change, a filter.</summary>
    [Fact]
    public void Keys_built_at_run_time_exist()
    {
        var keys = EditionRules.Sections.Select(s => "editions.Section." + s)
            .Concat(Enum.GetNames<Contracts.Editions.EditionChangeKind>().Select(k => "editions.Kind." + k))
            .Concat(Web.Pages.Settings.ModulesModel.Filters.Select(f => "modules.Filter." + f))
            .Concat(Enum.GetNames<ModuleArea>().Select(a => "kernel.Area." + a));
        Assert.Empty(keys.SelectMany(k => BizLanguages.Codes.Where(l => !TextCatalog.Has(k, l)).Select(l => $"{k} ({l})")));
    }

    [Fact]
    public void A_module_a_kind_of_record_or_a_range_that_is_not_there_is_no_problem_of_the_file()
    {
        var said = EditionRules.Problems(
            EditionFile.Read("x1.json", """{ "id": "x1", "version": 1, "modules": { "on": ["later"] }, "fields": [ { "record": "later.thing", "key": "k", "type": "Text", "label": { "de": "K", "en": "K" } } ], "numbers": { "later.range": "L-{NNN}" }, "home": ["later.tile"] }"""),
            new EditionKnown((_, _) => true));
        Assert.Empty(said);
    }
}
