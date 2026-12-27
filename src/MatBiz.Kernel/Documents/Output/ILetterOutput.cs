using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Rendering;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>A column of the table of a letter.</summary>
/// <param name="Heading">The heading.</param>
/// <param name="Weight">Its share of the width.</param>
/// <param name="Right">Whether its values are right-aligned (amounts).</param>
public sealed record LetterColumn(string Heading, float Weight = 1f, bool Right = false);

/// <summary>A label with its value, ready to print.</summary>
/// <param name="Label">The label.</param>
/// <param name="Value">The value.</param>
public sealed record LetterFact(string Label, string Value);

/// <summary>A table of a <see cref="LetterSection"/>.</summary>
/// <param name="Columns">The columns.</param>
/// <param name="Rows">The rows, a value per column.</param>
public sealed record LetterTable(IReadOnlyList<LetterColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>A section of a longer letter (S-03): a heading, a text and tables under it.</summary>
/// <param name="Heading">The heading.</param>
/// <param name="Text">The text; its line breaks are kept. Null for none.</param>
/// <param name="Tables">The tables.</param>
/// <param name="Closing">The text below the tables; null for none.</param>
public sealed record LetterSection(string Heading, string? Text, IReadOnlyList<LetterTable> Tables, string? Closing = null);

/// <summary>
/// A letter of the company that is no document of the document core (V-10: a dunning letter). Every value is ready to print in <see cref="Language"/>; the letterhead comes from
/// the company. It can be stored as JSON and drawn again.
/// </summary>
public sealed record LetterInput
{
    /// <summary>The title beside the address ("Zahlungserinnerung").</summary>
    public required string Title { get; init; }

    /// <summary>The number of the letter; null for none.</summary>
    public string? Number { get; init; }

    /// <summary>The language of the letter (<c>de</c>, <c>en</c>).</summary>
    public required string Language { get; init; }

    /// <summary>The name of the contact, for an address without one.</summary>
    public string? RecipientName { get; init; }

    /// <summary>The address in the window; null prints the name alone.</summary>
    public DocumentAddressDto? Address { get; init; }

    /// <summary>The facts under the title (number, date, customer number).</summary>
    public IReadOnlyList<LetterFact> Facts { get; init; } = [];

    /// <summary>The text before the table; its line breaks are kept.</summary>
    public string? Text { get; init; }

    /// <summary>The columns of the table; none for a letter without one.</summary>
    public IReadOnlyList<LetterColumn> Columns { get; init; } = [];

    /// <summary>The rows, a value per column.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = [];

    /// <summary>The sums under the table; none for a letter without them.</summary>
    public IReadOnlyList<LetterFact> Sums { get; init; } = [];

    /// <summary>The amount the letter asks for, under the sums; null for none.</summary>
    public LetterFact? Total { get; init; }

    /// <summary>The sections after the sums; none for a letter without them.</summary>
    public IReadOnlyList<LetterSection> Sections { get; init; } = [];

    /// <summary>The text after the sums; its line breaks are kept.</summary>
    public string? Closing { get; init; }
}

/// <summary>
/// Letters on the paper of the company for modules (V-10), so none of them needs MatBiz.Rendering: the same letterhead, design and footer as its documents. It checks no right: the module
/// that writes the letter does. Bytes only: storing them, file name and headers belong to the caller.
/// </summary>
public interface ILetterOutput
{
    /// <summary>The PDF of <paramref name="letter"/> on today's stationery of the actor's company.</summary>
    /// <exception cref="Contracts.BizException"><c>no_company</c>.</exception>
    Task<byte[]> RenderAsync(LetterInput letter, CancellationToken ct = default);
}

/// <summary><see cref="ILetterOutput"/> with <see cref="LetterPdf"/>.</summary>
internal sealed class LetterOutput(IBizHost host, ICompanyReader companies, StationeryService stationery, ITaxProfiles taxes) : ILetterOutput
{
    public async Task<byte[]> RenderAsync(LetterInput letter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(letter);
        if (host.Actor.CompanyId is null)
        {
            throw new Contracts.BizException("no_company", "kernel.Error.NoCompany");
        }

        var language = Texts.BizLanguages.Normalize(letter.Language);
        var company = await companies.CurrentAsync(ct);
        var profile = await taxes.ForCompanyAsync(ct);
        var letterhead = PrintStationeryFactory.Build(
            PrintCompany.Of(company, profile),
            await stationery.ValuesAsync(ct),
            stationery.Defaults,
            await companies.LogoAsync(ct),
            language,
            vatIdLabel: profile.VatIdLabelKey is { } vatIdLabel ? TaxTexts.Get(vatIdLabel, language) : null);
        return LetterPdf.Render(
            new PrintLetter
            {
                Title = letter.Title,
                Number = letter.Number,
                Language = PrintDocumentBuilder.CultureOf(language),
                Facts = [.. letter.Facts.Select(f => new PrintFact(f.Label, f.Value))],
                RecipientLines = PrintDocumentBuilder.Recipient(letter.Address, letter.RecipientName, null, null, null, company.Country),
                Text = letter.Text,
                Columns = [.. letter.Columns.Select(c => new PrintLetterColumn(c.Heading, c.Weight, c.Right))],
                Rows = letter.Rows,
                Sums = [.. letter.Sums.Select(s => new PrintLetterSum(s.Label, s.Value)), .. letter.Total is { } total ? new[] { new PrintLetterSum(total.Label, total.Value, Strong: true) } : []],
                Sections =
                [
                    .. letter.Sections.Select(s => new PrintSection(
                        s.Heading, s.Text, [.. s.Tables.Select(t => new PrintSectionTable([.. t.Columns.Select(c => new PrintLetterColumn(c.Heading, c.Weight, c.Right))], t.Rows))], s.Closing)),
                ],
                ClosingText = letter.Closing,
            },
            letterhead);
    }
}

/// <summary>How a letter writes days and money: as the documents of the company do, in the language of the letter.</summary>
public static class LetterFormat
{
    /// <summary>A day (<c>18.10.2026</c>, <c>18/10/2026</c>); empty for none.</summary>
    public static string Day(DateOnly? day, string language) => Of(language).Date(day);

    /// <summary>An amount with its currency (<c>1.234,50 €</c>, <c>1,234.50 €</c>).</summary>
    public static string Money(decimal amount, string currency, string language) => Of(language).Money(amount, currency);

    private static DocFmt Of(string language) => DocFmt.For(PrintDocumentBuilder.CultureOf(Texts.BizLanguages.Normalize(language)));
}
