using System.Globalization;
using System.Security.Cryptography;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Texts;
using MatBiz.Site.Models;

namespace MatBiz.Site.Business;

/// <summary>
/// The statement at the end of an invoice of a site: what was done in all, every invoice before with the tax it was billed with, this one, what the customer keeps back, what is to be
/// paid now, and for a private customer the labour. Its lines are known by their fixed words, in every language, so it is found and written anew when something changed; what a person
/// wrote around it stays, also right above or below it without an empty line.
/// </summary>
internal static class SiteStatement
{
    /// <summary>Stands where a value goes when the fixed words of a line are looked for.</summary>
    private const string Hole = "\u0001";

    /// <summary>The texts of the lines below the heading.</summary>
    private static readonly string[] LineKeys =
    [
        "site.Statement.Total", "site.Statement.Earlier", "site.Statement.Current", "site.Statement.RetentionDue", "site.Statement.Retention", "site.Statement.Payable",
        "site.Statement.RetentionTotal", "site.Statement.Labour",
    ];

    /// <summary>The statement as text, in the language of the invoice.</summary>
    public static string Write(BuildingSite site, SiteInvoice row, DocumentDto document, IReadOnlyList<InvoiceOfSite> earlier, IReadOnlyList<TaxShare>? labour, string language)
    {
        var statement = ProgressBilling.Statement(
            [.. earlier.Select(e => e.Billed)], new BilledInvoice(document.Id, SiteInvoices.SharesOf(document), row.RetentionPercent), document.Totals.Rounding);
        string Money(decimal amount) => LetterFormat.Money(amount, document.Currency, language);
        string Amounts(IReadOnlyList<TaxShare> shares) => string.Join("; ", shares.Select(s => s.Percent == 0m && s.Tax == 0m
            ? Text.In(language, "site.Statement.Net", Money(s.Net))
            : Text.In(language, "site.Statement.NetTax", Money(s.Net), Number(s.Percent, language), Money(s.Tax))));

        List<string> lines =
        [
            Heading(site.Number, language),
            Text.In(language, "site.Statement.Total", Money(statement.Total.Sum(t => t.Gross)), Amounts(statement.Total)),
        ];
        lines.AddRange(earlier.Select(e => Text.In(
            language,
            "site.Statement.Earlier",
            Name(e.Row?.Kind, e.Row?.Sequence, language),
            e.Document.Number ?? string.Empty,
            LetterFormat.Day(e.Document.DocumentDate, language),
            Money(e.Billed.Gross),
            Amounts(e.Taxes))));
        lines.Add(Text.In(language, "site.Statement.Current", Money(statement.Current.Gross), Amounts(statement.Current.Taxes)));
        if (statement.Retention != 0m)
        {
            lines.Add(row.RetentionDueDate is { } due
                ? Text.In(language, "site.Statement.RetentionDue", Number(row.RetentionPercent, language), Money(statement.Retention), LetterFormat.Day(due, language))
                : Text.In(language, "site.Statement.Retention", Number(row.RetentionPercent, language), Money(statement.Retention)));
        }

        lines.Add(Text.In(language, "site.Statement.Payable", Money(statement.Payable)));
        if (statement.RetentionTotal != statement.Retention)
        {
            lines.Add(Text.In(language, "site.Statement.RetentionTotal", Money(statement.RetentionTotal)));
        }

        if (labour is { Count: > 0 })
        {
            lines.Add(Text.In(language, "site.Statement.Labour", Money(labour.Sum(l => l.Gross)), Amounts(labour)));
        }

        return string.Join('\n', lines);
    }

    /// <summary>What an invoice of a site is called: "2. Abschlagsrechnung", "Schlussrechnung", or "Rechnung" for one that was made without the site.</summary>
    public static string Name(SiteInvoiceKind? kind, int? sequence, string language) => kind switch
    {
        SiteInvoiceKind.Progress => Text.In(language, "site.Invoice.Progress", sequence ?? 0),
        SiteInvoiceKind.Final => Text.In(language, "site.Invoice.Final"),
        _ => Text.In(language, "site.Invoice.Other"),
    };

    /// <summary>The subject of an invoice.</summary>
    public static string Subject(BuildingSite site, SiteInvoiceKind kind, int sequence, string language)
    {
        const int longest = 200;
        return SiteScope.Cut($"{Name(kind, sequence, language)}, {site.Number} {site.Name}", longest);
    }

    /// <summary><paramref name="closing"/> with <paramref name="statement"/> instead of the one it had, or at its end.</summary>
    public static string Put(string? closing, string number, string statement)
    {
        var (before, _, after) = Split(closing, number);
        List<string> parts = [.. Paragraphs(before), statement, .. Paragraphs(after)];
        return string.Join("\n\n", parts);
    }

    /// <summary>Whether <paramref name="closing"/> has <paramref name="statement"/>, once, and no line of another one beside it.</summary>
    public static bool Has(string? closing, string number, string statement) =>
        Split(closing, number).Own.SequenceEqual(statement.Split('\n').Select(l => l.Trim()), StringComparer.Ordinal);

    /// <summary>The lines of a text: those of a statement of the site, and what stands before and after the first of them. A form sends the ends of lines its own way.</summary>
    private static (List<string> Before, List<string> Own, List<string> After) Split(string? text, string number)
    {
        var headings = BizLanguages.Codes.Select(l => Heading(number, l)).ToHashSet(StringComparer.Ordinal);
        var patterns = BizLanguages.Codes.SelectMany(l => LineKeys.Select(k => Text.In(l, k, Hole, Hole, Hole, Hole, Hole).Split(Hole))).ToList();
        var (before, own, after) = (new List<string>(), new List<string>(), new List<string>());
        foreach (var line in (text ?? string.Empty).ReplaceLineEndings("\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (headings.Contains(trimmed) || patterns.Exists(p => Fits(trimmed, p)))
            {
                own.Add(trimmed);
            }
            else
            {
                (own.Count == 0 ? before : after).Add(line);
            }
        }

        return (before, own, after);
    }

    /// <summary>Whether <paramref name="line"/> has all of <paramref name="words"/> in their order, the first at its start and the last at its end. Half of them are a sentence of a person.</summary>
    private static bool Fits(string line, string[] words)
    {
        if (!line.StartsWith(words[0], StringComparison.Ordinal))
        {
            return false;
        }

        var at = words[0].Length;
        foreach (var word in words[1..^1])
        {
            var found = line.IndexOf(word, at, StringComparison.Ordinal);
            if (found < 0)
            {
                return false;
            }

            at = found + word.Length;
        }

        return line.Length - words[^1].Length >= at && line.EndsWith(words[^1], StringComparison.Ordinal);
    }

    private static IEnumerable<string> Paragraphs(List<string> lines) =>
        string.Join('\n', lines).Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim('\n')).Where(p => p.Length > 0);

    private static string Heading(string number, string language) => Text.In(language, "site.Statement.Title", number);

    private static string Number(decimal value, string language) => value.ToString("0.##", HomeClock.CultureOf(language));

    /// <summary>
    /// The id of a line of an invoice that has no line of an order as its source: the same for the same work on the same invoice, so what is missing on it can be found without a table
    /// that repeats the document.
    /// </summary>
    public static Guid LineId(Guid document, Guid source)
    {
        Span<byte> seed = stackalloc byte[32];
        document.TryWriteBytes(seed);
        source.TryWriteBytes(seed[16..]);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(seed, hash);

        // a uuid of version 8 (made from data of its own)
        hash[6] = (byte)((hash[6] & 0x0F) | 0x80);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16], bigEndian: true);
    }
}
