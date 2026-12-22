namespace MatBiz.Web.Areas.Documents;

/// <summary>The addresses of the pages of the module "Dokumente".</summary>
public static class DocumentPaths
{
    /// <summary>The page of a document.</summary>
    public static string Details(Guid id) => "/documents/Details?id=" + id.ToString("D");

    /// <summary>The page that changes what describes a document.</summary>
    public static string Edit(Guid id) => "/documents/Edit?id=" + id.ToString("D");

    /// <summary>The download of a version (the current one without <paramref name="version"/>): a handler of the page of the document.</summary>
    public static string Download(Guid id, int? version = null) =>
        Details(id) + "&handler=Download" + (version is { } number ? "&version=" + number.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty);
}
