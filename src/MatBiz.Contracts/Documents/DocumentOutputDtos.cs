using System.Text.Json.Serialization;

namespace MatBiz.Contracts.Documents;

/// <summary>What is stored with an issued document (V-07, V-08). Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DocumentArtifactKind>))]
public enum DocumentArtifactKind
{
    /// <summary>The PDF as it was issued; what counts.</summary>
    Pdf,

    /// <summary>The print model and the stationery of the day of issue (JSON): the page images of the preview are drawn from it.</summary>
    PrintModel,

    /// <summary>The XML of the e-invoice (V-08, profile in <see cref="DocumentArtifactDto.Profile"/>): the record to keep.</summary>
    Xml,
}

/// <summary>Whether and how a document is an e-invoice after EN 16931 (V-08). Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EInvoiceFormat>))]
public enum EInvoiceFormat
{
    /// <summary>No e-invoice: the PDF alone.</summary>
    None,

    /// <summary>ZUGFeRD in the profile EN 16931: a PDF/A-3 with the XML inside.</summary>
    Zugferd,

    /// <summary>XRechnung (for public buyers, with the Leitweg-ID): the XML is the invoice, the PDF a copy to read.</summary>
    XRechnung,
}

/// <summary>The names of the e-invoice (V-08): the profiles stored with the XML and the setting of the default format.</summary>
public static class EInvoiceFormats
{
    /// <summary>The profile of the XML of a ZUGFeRD e-invoice.</summary>
    public const string ZugferdProfile = "zugferd-en16931";

    /// <summary>The profile of the XML of an XRechnung.</summary>
    public const string XRechnungProfile = "xrechnung";

    /// <summary>The setting of the kernel (per company) with the format new documents to businesses start with; V-09 applies it.</summary>
    public const string DefaultFormatSetting = "doc.einvoice.defaultFormat";

    /// <summary>The type of the XML.</summary>
    public const string ContentType = "application/xml";

    /// <summary>The longest buyer reference (Leitweg-ID).</summary>
    public const int BuyerReferenceLength = 100;

    /// <summary>The profile of <paramref name="format"/>; null for <see cref="EInvoiceFormat.None"/>.</summary>
    public static string? ProfileOf(EInvoiceFormat format) => format switch
    {
        EInvoiceFormat.Zugferd => ZugferdProfile,
        EInvoiceFormat.XRechnung => XRechnungProfile,
        _ => null,
    };
}

/// <summary>A file of a document: the PDF (fresh for a draft, the stored bytes for an issued one) or the XML of its e-invoice.</summary>
/// <param name="FileName">The name to save it under.</param>
/// <param name="ContentType">The type (<c>application/pdf</c>, <c>application/xml</c>).</param>
/// <param name="Content">The bytes.</param>
/// <param name="Sha256">The SHA-256 of the bytes in lower case hex.</param>
public sealed record DocumentFile(string FileName, string ContentType, byte[] Content, string Sha256);

/// <summary>A page of a document as an image (PNG).</summary>
/// <param name="Content">The PNG.</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="PageCount">How many pages the document has.</param>
/// <param name="Dpi">The resolution it was drawn in.</param>
public sealed record DocumentPreview(byte[] Content, int Page, int PageCount, int Dpi);

/// <summary>A file stored with an issued document.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Profile">The profile (an e-invoice's, V-08); empty for the PDF and the print model.</param>
/// <param name="FileName">The name of the file.</param>
/// <param name="Length">Its size in bytes.</param>
/// <param name="Sha256">The SHA-256 of the bytes in lower case hex.</param>
public sealed record DocumentArtifactDto(DocumentArtifactKind Kind, string Profile, string FileName, long Length, string Sha256);

/// <summary>The choices of the stationery, as the paper knows them (the same words as <c>MatBiz.Rendering</c>).</summary>
public static class StationeryChoices
{
    /// <summary>The designs: grey areas, fine lines only, the accent.</summary>
    public static IReadOnlyList<string> Designs { get; } = ["classic", "lines", "accent"];

    /// <summary>Where the logo stands: left, in the middle, right.</summary>
    public static IReadOnlyList<string> Layouts { get; } = ["classic", "centered", "right"];

    /// <summary>How large the logo is (12, 16, 22 mm high).</summary>
    public static IReadOnlyList<string> LogoSizes { get; } = ["small", "medium", "large"];

    /// <summary>The most columns of the footer.</summary>
    public const int MaxFooterColumns = 4;
}

/// <summary>
/// The stationery of the company (V-07): how its documents look. The logo belongs to the master data (<c>ICompanyReader.LogoAsync</c>); here
/// are only its size and place. Values the company never chose are the defaults.
/// </summary>
public sealed record StationeryDto
{
    /// <summary><see cref="StationeryChoices.Designs"/>.</summary>
    public required string Design { get; init; }

    /// <summary><see cref="StationeryChoices.Layouts"/>.</summary>
    public required string Layout { get; init; }

    /// <summary><see cref="StationeryChoices.LogoSizes"/>.</summary>
    public required string LogoSize { get; init; }

    /// <summary>The accent (<c>#rrggbb</c>).</summary>
    public required string AccentColor { get; init; }

    /// <summary>A line in handwriting beside the closing text; null for none.</summary>
    public string? Signature { get; init; }

    /// <summary>The columns of the footer written by hand, with placeholders (<c>{Name}</c>, <c>{Iban}</c> …); empty: made from the master data.</summary>
    public IReadOnlyList<string> FooterColumns { get; init; } = [];

    /// <summary>The standard columns of the footer in the language of the company, with placeholders (to start writing one's own from).</summary>
    public IReadOnlyList<string> DefaultFooterColumns { get; init; } = [];

    /// <summary>The placeholders a column of the footer may use.</summary>
    public IReadOnlyList<string> FooterPlaceholders { get; init; } = [];

    /// <summary>Whether the company has chosen anything (false: every value is the default).</summary>
    public bool IsSaved { get; init; }

    /// <summary>The revision; 0 while nothing is saved.</summary>
    public long Revision { get; init; }

    /// <summary>What saving it unchanged would send.</summary>
    public StationeryInput ToInput() => new()
    {
        Design = Design,
        Layout = Layout,
        LogoSize = LogoSize,
        AccentColor = AccentColor,
        Signature = Signature,
        FooterColumns = FooterColumns,
    };
}

/// <summary>What a page or a client sends to save the stationery. Empty values take the default.</summary>
public sealed record StationeryInput
{
    public string? Design { get; init; }

    public string? Layout { get; init; }

    public string? LogoSize { get; init; }

    /// <summary><c>#</c> and six hex digits.</summary>
    public string? AccentColor { get; init; }

    /// <summary>At most 60 characters.</summary>
    public string? Signature { get; init; }

    /// <summary>At most four texts of at most 1000 characters; all empty (or the standard) keeps none.</summary>
    public IReadOnlyList<string>? FooterColumns { get; init; }

    /// <summary>The revision the client saw (for the API; a page sends it as its own field).</summary>
    public long? Revision { get; init; }
}
