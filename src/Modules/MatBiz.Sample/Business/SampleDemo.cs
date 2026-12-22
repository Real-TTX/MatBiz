using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;

namespace MatBiz.Sample.Business;

/// <summary>
/// The demo data of the sample module: one note about the sample company, through <see cref="SampleService"/> like every seeder. It finds
/// its note by the title and adds it only when it is missing. Until K-01 gives the module a table the note lives in memory, so it is there
/// for the process that seeded it (the tests); <c>--demo</c> shows the way.
/// </summary>
public sealed class SampleDemo(SampleService notes, IBizHost host) : IDemoData
{
    /// <summary>The key of the note's title in the catalogue.</summary>
    public const string TitleKey = "sample.Note.Demo.Title";

    /// <summary>The key of the note's text in the catalogue.</summary>
    public const string TextKey = "sample.Note.Demo.Text";

    public int Order => 900;

    public string Key => "sample";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var title = Text.In(host.Actor.Language, TitleKey);
        var existing = (await notes.ListAsync(ct)).FirstOrDefault(n => n.Title == title);
        var note = existing ?? await notes.AddAsync(TitleKey, TextKey, ct);
        context.Remember("sample.note", note.Id);
    }
}
