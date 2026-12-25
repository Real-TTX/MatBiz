using MatBiz.Contracts.Extensions;

namespace MatBiz.Web.Documents;

/// <summary>The fields of extensions of a line in a form of its own (K-13): the partial <c>_LineFields</c> draws them, each as <c>Ext[&lt;prefix&gt;&lt;extension&gt;.&lt;key&gt;]</c>.</summary>
/// <param name="Fields">The fields, by the id of their extension.</param>
/// <param name="Typed">What was typed, by the name in the brackets.</param>
/// <param name="Prefix">What stands before the extension: several lines in one form.</param>
public sealed record LineFieldsModel(IReadOnlyList<(string ExtensionId, LineFieldDto Field)> Fields, IReadOnlyDictionary<string, string?> Typed, string Prefix = "")
{
    /// <summary>The name of a field in the brackets.</summary>
    public string KeyOf(string extensionId, LineFieldDto field) => Prefix + extensionId + "." + field?.Key;
}
