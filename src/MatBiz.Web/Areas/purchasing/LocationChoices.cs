using MatBiz.Contracts.Purchasing;
using MatBiz.Purchasing.Business;
using MatUi.Razor;

namespace MatBiz.Web.Areas.Purchasing;

/// <summary>The locations goods can go to, as choices: the default one first. Empty when there is nothing to choose (no module stock, or one location).</summary>
internal static class LocationChoices
{
    public static async Task<IReadOnlyList<Choice>> ListAsync(ReceiptService receipts, CancellationToken ct)
    {
        var locations = await receipts.LocationsAsync(ct);
        return locations.Count > 1 ? [.. locations.Select(l => new Choice(l.Id.ToString("D"), l.Name))] : [];
    }

    /// <summary>
    /// The same for the field of a goods receipt. A draft whose location (<paramref name="chosen"/>) is out of use has to take another one, so the only
    /// one left is a choice then too.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, IReadOnlyList<Choice>>> ForFieldAsync(ReceiptService receipts, CancellationToken ct, string? chosen = null)
    {
        var choices = await ListAsync(receipts, ct);
        if (choices.Count == 0 && !string.IsNullOrWhiteSpace(chosen))
        {
            var left = await receipts.LocationsAsync(ct);
            choices = left.All(l => !string.Equals(l.Id.ToString("D"), chosen, StringComparison.OrdinalIgnoreCase)) ? [.. left.Select(l => new Choice(l.Id.ToString("D"), l.Name))] : [];
        }

        return new Dictionary<string, IReadOnlyList<Choice>>(StringComparer.Ordinal) { [PurchasingDocuments.Location] = choices };
    }
}
