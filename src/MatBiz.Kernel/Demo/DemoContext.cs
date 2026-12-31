using System.Collections.Concurrent;

namespace MatBiz.Kernel.Demo;

/// <summary>
/// What the seeders of one run share: the fixed master data of the sample company (<see cref="Klangwerk"/>), the day the demo is made for
/// (<see cref="Today"/>), the company the seeders work in (<see cref="CompanyId"/>) and the ids one seeder leaves for the next
/// (<see cref="Remember(string, long)"/>, <see cref="Find"/>; ids outside the database with <see cref="Remember(string, Guid)"/>, <see cref="FindAppId"/>).
/// </summary>
public sealed class DemoContext
{
    /// <summary>The company seeders before the company seeder (<c>CompanyDemo</c>, order 10) work in: the number the first company of a new database gets.</summary>
    public const long DefaultCompanyId = 1;

    private readonly ConcurrentDictionary<string, long> _ids = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Guid> _appIds = new(StringComparer.Ordinal);

    /// <param name="today">The day the demo is made for, in the time zone of the company.</param>
    public DemoContext(DateOnly today)
    {
        Today = today;
    }

    /// <summary>The fixed master data of the sample company.</summary>
    public static KlangwerkData Klangwerk { get; } = new();

    /// <summary>The day the demo is made for (the host's clock, Europe/Berlin): dates and amounts of documents hang on it.</summary>
    public DateOnly Today { get; }

    /// <summary>The day <paramref name="days"/> before <see cref="Today"/>; early in January that is one of last year.</summary>
    public DateOnly Ago(int days) => Today.AddDays(-days);

    /// <summary>As <see cref="Ago"/>, but never before 1 January: for the last document of a kind, whose number the mockups name with the year of today.</summary>
    public DateOnly AgoThisYear(int days) => Ago(days) is var day && day.Year == Today.Year ? day : new DateOnly(Today.Year, 1, 1);

    /// <summary>
    /// Where a range that counts per year has to start this year so that the last document of <paramref name="dates"/> gets the number <paramref name="last"/>. What is dated
    /// last year counts there from 1.
    /// </summary>
    public long FirstNumber(long last, params IEnumerable<DateOnly> dates) => last + 1 - dates.Count(d => d.Year == Today.Year);

    /// <summary>
    /// The company the seeders work in: <see cref="DemoSeeder"/> runs each of them as the system in it. <see cref="DefaultCompanyId"/> until the
    /// company seeder (<c>CompanyDemo</c>, K-02) sets the key of the sample company it made or found.
    /// </summary>
    public long CompanyId { get; set; } = DefaultCompanyId;

    /// <summary>Every id remembered so far, by key.</summary>
    public IReadOnlyDictionary<string, long> Remembered => _ids;

    /// <summary>Keeps the id of a record under <paramref name="key"/> (<c>&lt;seeder key&gt;.&lt;name&gt;</c>, e.g. <c>company.klangwerk</c>) for later seeders.</summary>
    public void Remember(string key, long id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _ids[key] = id;
    }

    /// <summary>The id remembered under <paramref name="key"/>; null when no seeder remembered it.</summary>
    public long? Find(string key) => _ids.TryGetValue(key, out var id) ? id : null;

    /// <summary>The id remembered under <paramref name="key"/>.</summary>
    /// <exception cref="InvalidOperationException">No seeder remembered it (a seeder with a lower <see cref="IDemoData.Order"/> is missing).</exception>
    public long Get(string key) => Find(key) ?? throw new InvalidOperationException($"No demo seeder remembered '{key}'.");

    /// <summary>Keeps the id of a record outside the database (its <c>AppId</c>, the <c>Id</c> of its DTO) under <paramref name="key"/> for later seeders.</summary>
    public void Remember(string key, Guid appId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _appIds[key] = appId;
    }

    /// <summary>The app id remembered under <paramref name="key"/>; null when no seeder remembered it.</summary>
    public Guid? FindAppId(string key) => _appIds.TryGetValue(key, out var id) ? id : null;

    /// <summary>The app id remembered under <paramref name="key"/>.</summary>
    /// <exception cref="InvalidOperationException">No seeder remembered it.</exception>
    public Guid GetAppId(string key) => FindAppId(key) ?? throw new InvalidOperationException($"No demo seeder remembered '{key}'.");
}

/// <summary>
/// The sample company of every demo, test and screenshot: „Klangwerk HiFi GmbH" from the mockups (docs/rebuild/mockups). Everything is
/// invented; the only domain is <c>.example</c>.
/// </summary>
public sealed class KlangwerkData
{
    /// <summary>The name of the company.</summary>
    public string Name => "Klangwerk HiFi GmbH";

    /// <summary>The short name (menus, the switcher).</summary>
    public string ShortName => "Klangwerk HiFi";

    public string Street => "Speicherstraße 12";

    public string PostalCode => "20457";

    public string City => "Hamburg";

    /// <summary>ISO 3166 code of the country.</summary>
    public string Country => "DE";

    /// <summary>The name of the country in German.</summary>
    public string CountryName => "Deutschland";

    public string Domain => "klangwerk.example";

    public string Email => "info@klangwerk.example";

    public string Website => "https://klangwerk.example";

    /// <summary>The court of registration and the number.</summary>
    public string RegisterCourt => "Amtsgericht Hamburg";

    public string RegisterNumber => "HRB 148221";

    /// <summary>The VAT id.</summary>
    public string VatId => "DE318204663";

    /// <summary>The IBAN as it is printed (groups of four).</summary>
    public string Iban => "DE34 2005 0550 1234 5678 90";

    public string Bank => "Hamburger Sparkasse";

    public string Bic => "HASPDEHHXXX";

    /// <summary>The time zone "today" is computed in.</summary>
    public string TimeZone => "Europe/Berlin";

    /// <summary>The stock locations, the first is the main one.</summary>
    public IReadOnlyList<string> Locations { get; } = ["Hauptlager", "Außenlager", "Werkstatt"];

    /// <summary>The first customer.</summary>
    public string FirstCustomer => "Hotel Hafenblick KG";

    /// <summary>The pattern of article numbers: <c>A-00009</c>.</summary>
    public string ArticleNumberPattern => "A-{0:00000}";

    /// <summary>The pattern of invoice numbers: <c>RE-2026-0412</c> (year, then a four digit counter).</summary>
    public string InvoiceNumberPattern => "RE-{0:0000}-{1:0000}";

    /// <summary>The article number of <paramref name="n"/>: 9 → <c>A-00009</c>.</summary>
    public string ArticleNumber(int n) => string.Format(System.Globalization.CultureInfo.InvariantCulture, ArticleNumberPattern, n);

    /// <summary>The invoice number of <paramref name="n"/> in <paramref name="year"/>: (2026, 412) → <c>RE-2026-0412</c>.</summary>
    public string InvoiceNumber(int year, int n) => string.Format(System.Globalization.CultureInfo.InvariantCulture, InvoiceNumberPattern, year, n);
}
