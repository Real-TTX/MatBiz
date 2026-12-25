using System.Globalization;
using System.Text;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Datev;

/// <summary>What stands in the first line of a DATEV file (https://developer.datev.de/de/file-formats/details/datev-format/format-description/header).</summary>
public sealed record DatevHeader
{
    /// <summary>When it was made.</summary>
    public required DateTime CreatedAt { get; init; }

    /// <summary>The number of the tax adviser ("Berater").</summary>
    public required int Consultant { get; init; }

    /// <summary>The number of the client ("Mandant").</summary>
    public required int Client { get; init; }

    /// <summary>The first day of the fiscal year the bookings are in.</summary>
    public required DateOnly FiscalYearStart { get; init; }

    /// <summary>How many digits a general ledger account has; a personal account has one more.</summary>
    public int AccountLength { get; init; } = 4;

    /// <summary>The first day of the bookings.</summary>
    public DateOnly From { get; init; }

    /// <summary>The last day of the bookings.</summary>
    public DateOnly To { get; init; }

    public string Currency { get; init; } = "EUR";

    public DatevChart Chart { get; init; }
}

/// <summary>A customer or supplier of the file with the master data.</summary>
public sealed record DatevPartyRow
{
    /// <summary>The personal account.</summary>
    public required string Account { get; init; }

    /// <summary>Whether it is a business; else nobody said what it is.</summary>
    public bool IsBusiness { get; init; }

    public string? Name { get; init; }

    public string? VatId { get; init; }

    public string? Street { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    /// <summary>The country as ISO code.</summary>
    public string? Country { get; init; }
}

/// <summary>
/// Writes files in the DATEV format "EXTF", main version 700: the booking batch (category 21, version 13) and customers and suppliers (category 16, version 5). Pure: it gives the text, who stores it
/// makes the bytes (windows-1252). Every line ends with CR LF, fields are parted by a semicolon, texts stand in quotes and a quote in them is doubled
/// (https://developer.datev.de/de/file-formats/details/datev-format/getting-started). Fields MatBiz has nothing for stay empty.
/// </summary>
public static class ExtfWriter
{
    /// <summary>The most bookings of a file (https://developer.datev.de/de/file-formats/details/datev-format/format-description).</summary>
    public const int MaxBookings = 99_999;

    /// <summary>The largest amount a booking can have: ten digits before the comma.</summary>
    public const decimal MaxAmount = 9_999_999_999.99m;

    private const string LineEnd = "\r\n";

    // the columns by their number in the description
    private const int Amount = 1, Side = 2, Currency = 3, Account = 7, Contra = 8, TaxKey = 9, Date = 10, Reference = 11, CounterOf = 12, Text = 14, Destination = 40, DestinationPercent = 41, Locked = 114,
        SupplyDay = 115, TaxPeriod = 116;

    private const int PartyAccount = 1, CompanyName = 2, OtherName = 6, PartyType = 7, VatCountry = 9, VatNumber = 10, AddressType = 15, Street = 16, PostalCode = 18, City = 19, Country = 20;

    /// <summary>The columns of the booking batch in their order.</summary>
    public static IReadOnlyList<string> BookingColumns { get; } = Columns("bookings");

    /// <summary>The columns of the file of customers and suppliers in their order.</summary>
    public static IReadOnlyList<string> PartyColumns { get; } = Columns("parties");

    /// <summary>The booking batch as text.</summary>
    /// <exception cref="ArgumentException">A booking the format cannot hold: too many of them, an amount of nothing or too large, a day outside the header.</exception>
    public static string Bookings(DatevHeader header, IReadOnlyCollection<DatevBooking> bookings)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(bookings);
        if (bookings.Count > MaxBookings)
        {
            throw new ArgumentException($"A file holds at most {MaxBookings} bookings.", nameof(bookings));
        }

        var text = new StringBuilder();
        // "Festschreibung" (21) is written as 0: an empty field means 1, and the tax adviser could no longer change what comes in
        Line(text,
        [
            .. Start(header, "21", "Buchungsstapel", "13"), Day(header.From), Day(header.To), Quote($"MatBiz {header.From:yyyy-MM-dd} - {header.To:yyyy-MM-dd}"), "\"\"", "1", "0", "0",
            Quote(DatevText.Fit(header.Currency, 3)), .. End(header),
        ]);
        Line(text, BookingColumns);
        var fields = new string[BookingColumns.Count];
        foreach (var booking in bookings)
        {
            if (booking.Amount is <= 0m or > MaxAmount || decimal.Round(booking.Amount, 2) != booking.Amount || booking.Date < header.From || booking.Date > header.To)
            {
                throw new ArgumentException($"The format has no room for the booking {booking.Reference} of {booking.Amount.ToString(CultureInfo.InvariantCulture)}.", nameof(bookings));
            }

            Array.Fill(fields, string.Empty);
            fields[Amount - 1] = Number(booking.Amount);
            fields[Side - 1] = booking.Debit ? "\"S\"" : "\"H\"";
            fields[Currency - 1] = Quote(DatevText.Fit(booking.Currency, 3));
            fields[Account - 1] = Digits(booking.Account);
            fields[Contra - 1] = Digits(booking.Contra);
            fields[TaxKey - 1] = "\"" + Digits(booking.TaxKey) + "\"";
            fields[Date - 1] = booking.Date.ToString("ddMM", CultureInfo.InvariantCulture);
            fields[Reference - 1] = Quote(DatevText.Reference(booking.Reference));
            fields[CounterOf - 1] = Quote(DatevText.Reference(booking.CounterOf));
            fields[Text - 1] = Quote(DatevText.Fit(booking.Text, DatevText.BookingTextLength));
            fields[Destination - 1] = Quote(DatevText.Fit(booking.Destination, 15));
            fields[DestinationPercent - 1] = booking.DestinationPercent is { } percent ? percent.ToString("00.00", CultureInfo.InvariantCulture).Replace('.', ',') : string.Empty;
            fields[Locked - 1] = "0";
            if (booking.TaxDay is { } day)
            {
                fields[SupplyDay - 1] = fields[TaxPeriod - 1] = day.ToString("ddMMyyyy", CultureInfo.InvariantCulture);
            }

            Line(text, fields);
        }

        return text.ToString();
    }

    /// <summary>Customers and suppliers as text.</summary>
    public static string Parties(DatevHeader header, IEnumerable<DatevPartyRow> parties)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(parties);
        var text = new StringBuilder();
        // master data has no period, label, kind, purpose, lock and currency
        Line(text, [.. Start(header, "16", "Debitoren/Kreditoren", "5"), string.Empty, string.Empty, "\"\"", "\"\"", string.Empty, string.Empty, string.Empty, "\"\"", .. End(header)]);
        Line(text, PartyColumns);
        var fields = new string[PartyColumns.Count];
        foreach (var party in parties)
        {
            Array.Fill(fields, string.Empty);
            fields[PartyAccount - 1] = Digits(party.Account);
            fields[(party.IsBusiness ? CompanyName : OtherName) - 1] = Quote(DatevText.Fit(party.Name, 50));
            fields[PartyType - 1] = party.IsBusiness ? "\"2\"" : "\"0\"";
            if (VatIdOf(party.VatId) is { } vat)
            {
                fields[VatCountry - 1] = Quote(DatevText.Fit(vat.Country, 2));
                fields[VatNumber - 1] = Quote(DatevText.Fit(vat.Number, 13));
            }

            // the postcode takes up to ten digits and nothing else: any other one stands before the town
            var postcode = party.PostalCode?.Trim() ?? string.Empty;
            var digits = postcode.Length is > 0 and <= 10 && postcode.All(char.IsAsciiDigit);
            if (!string.IsNullOrWhiteSpace(party.Street) || !string.IsNullOrWhiteSpace(party.City))
            {
                fields[AddressType - 1] = "\"STR\"";
            }

            fields[Street - 1] = Quote(DatevText.Fit(party.Street, 36));
            fields[PostalCode - 1] = Quote(digits ? postcode : string.Empty);
            fields[City - 1] = Quote(DatevText.Fit(digits ? party.City : postcode + " " + party.City, 30));
            fields[Country - 1] = Quote(DatevText.Fit(party.Country, 2));
            Line(text, fields);
        }

        return text.ToString();
    }

    /// <summary>A VAT ID of the EU as country and number: Greece as EL and Northern Ireland as XI, as the file wants it; null for none and for a number of another country (CHE, GB).</summary>
    public static (string Country, string Number)? VatIdOf(string? vatId)
    {
        var text = string.Concat((vatId ?? string.Empty).ToUpperInvariant().Where(char.IsAsciiLetterOrDigit));
        if (text.Length < 3 || !(EuCountries.Contains(text[..2]) || text.StartsWith("XI", StringComparison.Ordinal)))
        {
            return null;
        }

        return (text.StartsWith("GR", StringComparison.Ordinal) ? "EL" : text[..2], text[2..]);
    }

    private static IEnumerable<string> Start(DatevHeader header, string category, string name, string version) =>
    [
        "\"EXTF\"", "700", category, Quote(name), version, header.CreatedAt.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture), string.Empty, "\"MB\"", "\"MatBiz\"", "\"\"",
        header.Consultant.ToString(CultureInfo.InvariantCulture), header.Client.ToString(CultureInfo.InvariantCulture), Day(header.FiscalYearStart), header.AccountLength.ToString(CultureInfo.InvariantCulture),
    ];

    private static IEnumerable<string> End(DatevHeader header) =>
    [
        string.Empty, "\"\"", string.Empty, string.Empty, header.Chart switch { DatevChart.Skr03 => "\"03\"", DatevChart.Skr04 => "\"04\"", _ => "\"\"" }, string.Empty, string.Empty, "\"\"", "\"\"",
    ];

    private static void Line(StringBuilder text, IEnumerable<string> fields) => text.AppendJoin(';', fields).Append(LineEnd);

    private static string Day(DateOnly day) => day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string Number(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');

    private static string Quote(string text) => "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    /// <summary>An account or key: never anything but digits, for it stands without quotes.</summary>
    private static string Digits(string text) => text.All(char.IsAsciiDigit) ? text : throw new ArgumentException($"'{text}' is no account.", nameof(text));

    private static string[] Columns(string file)
    {
        using var stream = typeof(ExtfWriter).Assembly.GetManifestResourceStream($"MatBiz.Domain.Resources.Datev.{file}.txt") ?? throw new InvalidOperationException($"The columns {file} are missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return [.. reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(l => l[0] != '#')];
    }
}
