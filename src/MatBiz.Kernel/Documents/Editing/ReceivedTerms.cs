using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;

namespace MatBiz.Kernel.Documents.Editing;

/// <summary>
/// Whose the days to pay of a paper of a partner are (W-04): stated (on the paper, or typed) or only proposed from what is agreed with the supplier. Another
/// supplier replaces proposed ones and never stated ones. Zeros do not tell the two apart ("payable at once" is 0 days too), so the document carries a mark in
/// its field <see cref="PurchasingDocuments.TermsFrom"/>: <see cref="Stated"/>, or the number of days that were proposed. A mark whose number is no longer the
/// days of the document counts as stated: somebody typed another one.
/// </summary>
public static class ReceivedTerms
{
    /// <summary>The mark of days or a due date that stand on the paper or were typed.</summary>
    public const string Stated = "paper";

    /// <summary>The mark <paramref name="input"/> has by its values; null while nobody named any days.</summary>
    public static string? MarkOf(DocumentInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var mark = input.Fields is { } fields && fields.TryGetValue(PurchasingDocuments.TermsFrom, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (input.DueDate is not null || mark == Stated)
        {
            return Stated;
        }

        return mark == Days(input.PaymentTermDays) ? mark : mark is null && input.PaymentTermDays == 0 ? null : Stated;
    }

    /// <summary><paramref name="input"/> with the mark its values give.</summary>
    public static DocumentInput Marked(DocumentInput input) => With(input, MarkOf(input));

    /// <summary><paramref name="input"/> with terms somebody chose.</summary>
    public static DocumentInput AsStated(DocumentInput input) => With(input, Stated);

    /// <summary>
    /// <paramref name="input"/> with the days agreed with its supplier (null without a supplier or an agreement) where nobody stated any. A cash discount is never
    /// proposed: the one there is stands on the paper.
    /// </summary>
    public static DocumentInput Propose(DocumentInput input, int? agreed)
    {
        ArgumentNullException.ThrowIfNull(input);
        return MarkOf(input) == Stated ? AsStated(input) : With(input with { PaymentTermDays = agreed ?? 0 }, agreed is { } days ? Days(days) : null);
    }

    private static string Days(int days) => days.ToString(CultureInfo.InvariantCulture);

    private static DocumentInput With(DocumentInput input, string? mark)
    {
        var fields = (input.Fields ?? new Dictionary<string, JsonElement>()).Where(f => f.Key != PurchasingDocuments.TermsFrom).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
        if (mark is not null)
        {
            fields[PurchasingDocuments.TermsFrom] = JsonSerializer.SerializeToElement(mark);
        }

        return input with { Fields = fields.Count == 0 ? null : fields };
    }
}
