using System.Text;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Filing;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;

namespace MatBiz.Documents.Business;

/// <summary>
/// The demo data of the module "Dokumente" for Klangwerk: three small text files (the lease of the outside store, the insurance policy, the CE
/// declaration of conformity of an amplifier, which has a second version), through <see cref="DocumentService"/> like every seeder. It finds a
/// document by its title and adds only what is missing.
/// </summary>
public sealed class DocumentsDemo(DocumentService documents, IBizHost host) : IDemoData
{
    /// <summary>The document with two versions.</summary>
    private const string Conformity = "documents.Demo.Conformity.";

    /// <summary>The documents: the start of their keys in the catalogue (<c>Title</c>, <c>File</c>, <c>Text</c>, <c>Description</c>), their kind and tags.</summary>
    private static readonly (string Key, string Kind, string[] Tags)[] Seeds =
    [
        ("documents.Demo.Lease.", "contract", ["Miete", "Lager"]),
        ("documents.Demo.Policy.", "contract", ["Versicherung"]),
        (Conformity, "certificate", ["CE", "Verst\u00e4rker"]),
    ];

    public int Order => 800;

    public string Key => "documents";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var language = host.Actor.Language;
        foreach (var (key, kind, tags) in Seeds)
        {
            var title = Text.In(language, key + "Title");
            var found = await documents.ListAsync(new ListRequest { Search = title, PageSize = 50 }, ct);
            var id = found.Items.FirstOrDefault(d => d.Title == title)?.Id;
            if (id is null)
            {
                var input = new FiledDocumentInput { Title = title, Kind = kind, Tags = tags, Description = Text.In(language, key + "Description") };
                var file = Text.In(language, key + "File");
                id = (await documents.CreateAsync(input, Upload(file, Text.In(language, key + "Text")), ct: ct)).Id;
                if (key == Conformity)
                {
                    await documents.AddVersionAsync(id.Value, Upload(file, Text.In(language, key + "Text2")), Text.In(language, key + "Comment2"), ct);
                }
            }

            context.Remember("documents." + key["documents.Demo.".Length..^1].ToLowerInvariant(), id.Value);
        }
    }

    private static FileUpload Upload(string fileName, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return new FileUpload(fileName, bytes.Length, new MemoryStream(bytes));
    }
}
