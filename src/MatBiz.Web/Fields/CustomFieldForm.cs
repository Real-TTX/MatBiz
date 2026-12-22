using MatBiz.Contracts.Fields;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MatBiz.Web.Fields;

/// <summary>
/// The custom fields of a posted form (the half of <c>CustomFieldPost</c> of generation 2 that knows the request; the kernel stays free of
/// it): their names are <c>cf.&lt;key&gt;</c>, a reference adds <c>cf.&lt;key&gt;.label</c>. The partial <c>_CustomFields</c> writes them.
/// </summary>
public static class CustomFieldForm
{
    /// <summary>The prefix of the name of a custom field in a form.</summary>
    public const string Prefix = "cf.";

    /// <summary>The posted custom fields, key → texts, for <c>ICustomFields.ValidateAsync</c>.</summary>
    public static Dictionary<string, string[]> Read(IFormCollection form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var values = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (name, value) in form)
        {
            if (name.StartsWith(Prefix, StringComparison.Ordinal) && name.Length > Prefix.Length)
            {
                values[name[Prefix.Length..]] = [.. value.OfType<string>()];
            }
        }

        return values;
    }

    /// <summary>Puts the errors of a check at their fields (<c>cf.&lt;key&gt;</c>), in the words of <paramref name="text"/>.</summary>
    public static void AddErrors(ModelStateDictionary modelState, IReadOnlyDictionary<string, CustomFieldError> errors, Func<string, object[], string> text)
    {
        ArgumentNullException.ThrowIfNull(modelState);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(text);
        foreach (var (key, error) in errors)
        {
            modelState.AddModelError(Prefix + key, text(error.TextKey, [.. error.Args]));
        }
    }
}
