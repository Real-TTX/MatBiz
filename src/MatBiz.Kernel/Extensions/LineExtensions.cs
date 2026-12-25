using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;

namespace MatBiz.Kernel.Extensions;

/// <summary>
/// Extra fields a module adds to the lines of documents of other modules (K-13; a serial number, a batch, a lot), declared with
/// <see cref="LineManifest.LineExtension{T}"/>. Its data lie at the line under <see cref="Id"/>; V-04 stores them and calls
/// <see cref="ILineExtensions.ValidateAllAsync"/> when a document is saved and when it is finalised or booked, V-05 draws the fields in the
/// editor, V-07 prints <see cref="PrintTextAsync"/>.
/// </summary>
public interface ILineExtension
{
    /// <summary><c>&lt;module&gt;.&lt;name&gt;</c>: also the key the data lie under at the line.</summary>
    string Id { get; }

    /// <summary>Whether it adds to lines of <paramref name="scope"/> (the kind of document, whether it moves goods).</summary>
    bool AppliesTo(LineScope scope);

    /// <summary>
    /// The fields of <paramref name="line"/> with their values from <paramref name="data"/> (what lies under <see cref="Id"/>; null for none), in
    /// the language of the one who acts.
    /// </summary>
    Task<IReadOnlyList<LineFieldDto>> FieldsAsync(LineContext line, JsonElement? data, CancellationToken ct);

    /// <summary>
    /// Checks <paramref name="data"/> for <paramref name="line"/>: the cleaned data to keep, or errors by the key of the field. At
    /// <see cref="LineStage.Commit"/> it may refuse what it lets pass at <see cref="LineStage.Draft"/>.
    /// </summary>
    Task<LineExtensionResult> ValidateAsync(LineContext line, JsonElement? data, LineStage stage, CancellationToken ct);

    /// <summary>The line printed below the text of the position; null prints nothing.</summary>
    Task<string?> PrintTextAsync(LineContext line, JsonElement? data, CancellationToken ct);

    /// <summary>
    /// What a duplicate of the document keeps of <paramref name="data"/> (E-02): everything, unless it belongs to the one document alone (the numbers of pieces
    /// that left); null for nothing. A document made from another one takes the data along as they are.
    /// </summary>
    JsonElement? ForCopy(JsonElement data) => data;
}

/// <summary>The extensions of lines of the modules that are on in the company of the one who acts (K-13).</summary>
public interface ILineExtensions
{
    /// <summary>The extensions that apply to <paramref name="scope"/>, in the order of the modules.</summary>
    IReadOnlyList<ILineExtension> For(LineScope scope);

    /// <summary>
    /// Checks the data of <paramref name="line"/> (by the id of the extension) with every extension that applies to <paramref name="scope"/>:
    /// the data to keep by id, or the errors by the name of the field in a form, <c>ext.&lt;Id&gt;.&lt;Key&gt;</c>. Data of an extension that does not
    /// apply, or whose module is off, stay as they came (the module may be switched on again).
    /// </summary>
    Task<LineExtensionsResult> ValidateAllAsync(
        LineScope scope,
        LineContext line,
        IReadOnlyDictionary<string, JsonElement>? data,
        LineStage stage,
        CancellationToken ct = default);
}

/// <summary>What extensions print at a line: the same on paper and in an e-invoice.</summary>
internal static class LinePrinting
{
    /// <summary>The texts of <paramref name="printing"/> under <paramref name="line"/>, in their order; each knows what the others have to say there.</summary>
    public static async Task<List<string>> PrintAsync(this IReadOnlyList<ILineExtension> printing, DocumentDto document, DocumentLineDto line, string language, CancellationToken ct)
    {
        var context = new LineContext(document.TypeId, document.Id, line.Id, line.ItemId, line.Quantity)
        {
            Language = language,
            Printed = printing.Where(e => line.Extensions.ContainsKey(e.Id)).ToDictionary(e => e.Id, e => line.Extensions[e.Id], StringComparer.Ordinal),
        };
        var texts = new List<string>();
        foreach (var extension in printing)
        {
            JsonElement? data = context.Printed.TryGetValue(extension.Id, out var own) ? own : null;
            if (await extension.PrintTextAsync(context, data, ct) is { Length: > 0 } text)
            {
                texts.Add(text);
            }
        }

        return texts;
    }
}

/// <summary>An extension of lines in a manifest (<see cref="LineManifest.LineExtension{T}"/>).</summary>
/// <param name="Implementation">The <see cref="ILineExtension"/>.</param>
/// <param name="ModuleId">The module.</param>
public sealed record LineExtensionDefinition(Type Implementation, string ModuleId);

/// <summary>The declaration of an extension of lines in a module's manifest, through <see cref="ModuleBuilder.Add{T}"/>.</summary>
public static class LineManifest
{
    /// <summary>An extension of the lines of documents, asked while the module is on (its <see cref="ILineExtension.Id"/> begins with the module's id).</summary>
    public static ModuleBuilder LineExtension<TExtension>(this ModuleBuilder module)
        where TExtension : class, ILineExtension
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new LineExtensionDefinition(typeof(TExtension), module.ModuleId));
    }
}

/// <summary><see cref="ILineExtensions"/> over the manifests of the modules that are on.</summary>
internal sealed class LineExtensions(IBizHost host, IModules modules, IServiceProvider services) : ILineExtensions
{
    public IReadOnlyList<ILineExtension> For(LineScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (host.Actor.CompanyId is not { } company)
        {
            return [];
        }

        var found = new List<ILineExtension>();
        foreach (var definition in RecordParts.Of<LineExtensionDefinition>(modules, company, d => d.ModuleId))
        {
            var extension = RecordParts.Make<ILineExtension>(services, definition.Implementation);
            if (!extension.Id.StartsWith(definition.ModuleId + ".", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Module '{definition.ModuleId}': the extension of lines '{extension.Id}' must begin with '{definition.ModuleId}.'.");
            }

            if (extension.AppliesTo(scope))
            {
                found.Add(extension);
            }
        }

        return found;
    }

    public async Task<LineExtensionsResult> ValidateAllAsync(
        LineScope scope,
        LineContext line,
        IReadOnlyDictionary<string, JsonElement>? data,
        LineStage stage,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(line);
        var kept = new Dictionary<string, JsonElement>(data ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal);
        var errors = new Dictionary<string, LineFieldError>(StringComparer.Ordinal);
        foreach (var extension in For(scope))
        {
            JsonElement? own = data is not null && data.TryGetValue(extension.Id, out var value) ? value : null;
            var result = await extension.ValidateAsync(line, own, stage, ct);
            if (!result.Succeeded)
            {
                foreach (var (key, error) in result.Errors)
                {
                    errors[LineExtensionsResult.Prefix + extension.Id + (key.Length == 0 ? string.Empty : "." + key)] = error;
                }

                continue;
            }

            if (result.Data is { } cleaned && cleaned.ValueKind is not JsonValueKind.Undefined and not JsonValueKind.Null)
            {
                kept[extension.Id] = cleaned;
            }
            else
            {
                kept.Remove(extension.Id);
            }
        }

        return new LineExtensionsResult(kept, errors);
    }
}
