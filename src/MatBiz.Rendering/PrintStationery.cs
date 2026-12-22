namespace MatBiz.Rendering;

/// <summary>The logo of a company as the paper needs it: the bytes and whether they are an SVG (else PNG or JPEG).</summary>
/// <param name="Bytes">The image.</param>
/// <param name="IsSvg">Whether it is an SVG.</param>
public sealed record LogoImage(byte[] Bytes, bool IsSvg);

/// <summary>
/// The letterhead of a company: who writes (the lines of the company, the sender line in the window, the columns of the footer, already
/// filled) and how it looks (logo, accent, design, layout of the head, size of the logo, signature). Only values; MatBiz builds it from the
/// master data and the table <c>kernel.Stationery</c>.
/// </summary>
public sealed record PrintStationery
{
    /// <summary>The name and a second line of it: the head without a logo shows them, the metadata of the PDF name the first.</summary>
    public IReadOnlyList<string> CompanyLines { get; init; } = [];

    /// <summary>The small line of the sender above the address (name · street · postal code and city).</summary>
    public string SenderLine { get; init; } = string.Empty;

    /// <summary>The columns of the footer, each a list of lines (<see cref="DocumentFooter.Fill"/>); at most <see cref="DocumentFooter.MaxColumns"/>.</summary>
    public IReadOnlyList<IReadOnlyList<string>> FooterColumns { get; init; } = [];

    /// <summary>The logo; null writes the name instead.</summary>
    public LogoImage? LogoImage { get; init; }

    /// <summary>The colour of headings and the total (<c>#1d4ed8</c>); anything else takes the default.</summary>
    public string AccentColor { get; init; } = DocumentDesigns.DefaultAccent;

    /// <summary><see cref="DocumentDesigns"/>.</summary>
    public string Design { get; init; } = DocumentDesigns.Classic;

    /// <summary><see cref="DocumentLayouts"/>.</summary>
    public string Layout { get; init; } = DocumentLayouts.Classic;

    /// <summary><see cref="DocumentLogoSizes"/>.</summary>
    public string LogoSize { get; init; } = DocumentLogoSizes.Medium;

    /// <summary>A line in the handwriting of the document beside the closing text ("Danke!"); null shows nothing.</summary>
    public string? Signature { get; init; }

    /// <summary>The first of <see cref="CompanyLines"/>.</summary>
    public string CompanyName => CompanyLines.Count > 0 ? CompanyLines[0] : string.Empty;
}

/// <summary>The layouts of the head (<see cref="PrintStationery.Layout"/>): where the logo stands.</summary>
public static class DocumentLayouts
{
    /// <summary>Left.</summary>
    public const string Classic = "classic";

    /// <summary>In the middle.</summary>
    public const string Centered = "centered";

    /// <summary>Right.</summary>
    public const string Right = "right";

    public static IReadOnlyList<string> All { get; } = [Classic, Centered, Right];

    /// <summary>The layout, or <see cref="Classic"/> for anything unknown.</summary>
    public static string Of(string? layout) => All.Contains(layout) ? layout! : Classic;
}

/// <summary>
/// The sizes of the logo (<see cref="PrintStationery.LogoSize"/>): 12, 16 and 22 mm high, with the width it may take. The head has room for the
/// largest (<see cref="LetterFrame.HeadHeight"/>), so the address keeps its place in the window.
/// </summary>
public static class DocumentLogoSizes
{
    public const string Small = "small";

    public const string Medium = "medium";

    public const string Large = "large";

    public static IReadOnlyList<string> All { get; } = [Small, Medium, Large];

    /// <summary>The size, or <see cref="Medium"/> for anything unknown.</summary>
    public static string Of(string? size) => All.Contains(size) ? size! : Medium;

    /// <summary>The height and the widest width in mm.</summary>
    public static (float Height, float MaxWidth) Millimetres(string? size) => Of(size) switch
    {
        Small => (12, 55),
        Large => (22, 90),
        _ => (16, 70),
    };
}

/// <summary>
/// The designs of a document (<see cref="PrintStationery.Design"/>): <see cref="Classic"/> (a grey heading over the positions, a grey box for
/// the terms), <see cref="Lines"/> (no areas of colour, only fine lines) and <see cref="Accent"/> (heading and total in the accent, the
/// positions framed).
/// </summary>
public static class DocumentDesigns
{
    public const string Classic = "classic";

    public const string Lines = "lines";

    public const string Accent = "accent";

    /// <summary>The accent when none is given (a blue, MatBill's default); MatBiz passes its own.</summary>
    public const string DefaultAccent = "#1d4ed8";

    public static IReadOnlyList<string> All { get; } = [Classic, Lines, Accent];

    /// <summary>The design, or <see cref="Classic"/> for anything unknown.</summary>
    public static string Of(string? design) => All.Contains(design) ? design! : Classic;

    /// <summary>Whether <paramref name="value"/> is a colour as the paper takes it: <c>#</c> and six hex digits.</summary>
    public static bool IsColour(string? value) => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
}
