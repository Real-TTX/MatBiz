namespace MatBiz.Rendering.EInvoicing;

/// <summary>What the codes of an invoice in the model of EN 16931 mean here (W-04).</summary>
public static class InvoiceCodes
{
    /// <summary>The codes of UNTDID 1001 that are credit notes (EN 16931-1, BT-3).</summary>
    private static readonly HashSet<string> CreditNotes = new(StringComparer.Ordinal) { "81", "83", "261", "262", "296", "308", "381", "396", "420", "458", "532" };

    /// <summary>The units as people write them, by the code of UN/ECE Recommendation 20.</summary>
    private static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        ["H87"] = "Stk", ["C62"] = "Stk", ["EA"] = "Stk", ["PCE"] = "Stk", ["XPP"] = "Stk", ["NAR"] = "Stk",
        ["HUR"] = "Std", ["MIN"] = "Min", ["DAY"] = "Tag", ["WEE"] = "Woche", ["MON"] = "Monat", ["ANN"] = "Jahr", ["LS"] = "Pauschal",
        ["KGM"] = "kg", ["GRM"] = "g", ["TNE"] = "t", ["MTR"] = "m", ["KMT"] = "km", ["CMT"] = "cm", ["MMT"] = "mm",
        ["MTK"] = "m\u00b2", ["MTQ"] = "m\u00b3", ["LTR"] = "l", ["KWH"] = "kWh", ["PR"] = "Paar", ["SET"] = "Set",
    };

    /// <summary>Whether an invoice of the kind <paramref name="code"/> (BT-3) takes back.</summary>
    public static bool IsCreditNote(string? code) => code is not null && CreditNotes.Contains(code);

    /// <summary>The word for the unit <paramref name="code"/> (BT-130): ours, or the code itself when there is none; null without one or for something longer than a unit.</summary>
    public static string? Unit(string? code) => string.IsNullOrWhiteSpace(code) ? null : Units.GetValueOrDefault(code) ?? (code.Length <= 40 ? code : null);
}
