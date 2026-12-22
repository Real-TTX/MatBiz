using MatBiz.Kernel.Texts;
using MatBiz.Rendering;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>
/// The sample invoice of the page "Briefpapier" (as MatBill's <c>SampleDocument</c>): two positions at 19 % to a studio in Mannheim, in the
/// language of the company. Its words come from the catalogue (<c>doc.Sample.*</c>); it is a picture, never a document.
/// </summary>
internal static class SampleDocument
{
    /// <summary>The sample in <paramref name="language"/> (<c>de</c>, <c>en</c>) and <paramref name="currency"/>.</summary>
    public static PrintDocument Build(string language, string currency)
    {
        var culture = PrintDocumentBuilder.CultureOf(language);
        var labels = PrintLabels.For(culture);
        var fmt = DocFmt.For(culture);
        string T(string key) => Text.In(language, key);
        var date = new DateOnly(2026, 10, 20);
        var due = date.AddDays(14);
        PrintLine Line(int position, string key, decimal quantity, string unitKey, decimal price) => new()
        {
            Position = position,
            Name = T($"doc.Sample.{key}"),
            Description = T($"doc.Sample.{key}Text"),
            Quantity = quantity,
            Unit = T($"doc.Sample.{unitKey}"),
            UnitPrice = price,
            TaxPercent = 19m,
            Amount = quantity * price,
        };

        return new PrintDocument
        {
            Title = T("doc.Sample.Title"),
            Number = "RE-2026-0042",
            Language = culture,
            Currency = currency,
            Facts =
            [
                new(T("doc.Fact.Number"), "RE-2026-0042"),
                new(T("doc.Fact.Date"), fmt.Date(date)),
                new(T("doc.Fact.CustomerNumber"), "K-0001"),
                new(T("doc.Fact.DueDate"), fmt.Date(due)),
            ],
            RecipientLines = [T("doc.Sample.Recipient"), T("doc.Sample.RecipientContact"), T("doc.Sample.RecipientStreet"), "68159 Mannheim"],
            IntroText = T("doc.Sample.Intro"),
            Lines = [Line(1, "Line1", 1m, "Unit1", 1200m), Line(2, "Line2", 2m, "Unit2", 150m)],
            Totals = new PrintTotals
            {
                LinesTotal = 1500m,
                Net = 1500m,
                Tax = 285m,
                Gross = 1785m,
                TaxLines = [new PrintTaxLine(null, 19m, 1500m, 285m)],
            },
            Terms = PrintTexts.Expand(labels.TermsDue, 14, due, fmt),
            ClosingText = T("doc.Sample.Closing"),
        };
    }
}
