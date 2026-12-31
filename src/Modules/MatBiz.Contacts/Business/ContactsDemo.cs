using MatBiz.Contracts.Contacts;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Numbers;

namespace MatBiz.Contacts.Business;

/// <summary>
/// The contacts of the sample company „Klangwerk HiFi" (V-01), through the module's services like every seeder: customers, suppliers, a
/// supplier that is a customer too, a private customer, customers in France and Switzerland, a builder who owes the tax itself (§ 13b), a prospect and contact persons. The range goes on
/// at 10051, so „Café Elbblick" (the customer of the mockups) gets K-10057. A contact that exists (by name) is left as it is.
/// </summary>
public sealed class ContactsDemo(ContactService contacts, ContactLinkService links, AddressService addresses, ContactNoteService notes, NumberRangeService ranges) : IDemoData
{
    /// <summary>The name of the customer of the mockups.</summary>
    public const string CafeElbblick = "Caf\u00e9 Elbblick";

    /// <summary>Where the numbers of the demo start.</summary>
    public const long FirstNumber = 10051;

    public int Order => 100;

    public string Key => "contacts";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var existing = (await contacts.PickAsync(null, max: 50, ct: ct)).ToDictionary(c => c.Name, c => c.Id, StringComparer.Ordinal);
        if (existing.Count == 0)
        {
            await ranges.SetNextAsync(ContactsModule.NumberRange, FirstNumber, ct);
        }

        var k = DemoContext.Klangwerk;
        var ids = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var input in Contacts(k.FirstCustomer))
        {
            var name = input.Kind == ContactKind.Person ? string.Join(' ', new[] { input.FirstName, input.LastName }.OfType<string>()) : input.Name!;
            ids[name] = existing.TryGetValue(name, out var id) ? id : (await contacts.CreateAsync(input, ct)).Id;
        }

        foreach (var (key, id) in ids)
        {
            context.Remember("contacts." + key, id);
        }

        if (existing.Count > 0)
        {
            return;
        }

        // contact persons, further addresses and the history of the new contacts
        await links.LinkAsync(new LinkInput { PersonId = ids["Jule Martens"], CompanyId = ids[CafeElbblick], Position = "Inhaberin", Email = "jule@cafe-elbblick.example", IsPrimary = true }, ct);
        await links.LinkAsync(new LinkInput { PersonId = ids["Ines Brandt"], CompanyId = ids["Kanzlei Brandt & Partner"], Position = "Partnerin", IsPrimary = true }, ct);
        await links.LinkAsync(new LinkInput { PersonId = ids["Tom Hansen"], CompanyId = ids["Nordlicht Audio GmbH"], Position = "Vertrieb", Department = "Innendienst", IsPrimary = true }, ct);
        await addresses.SaveAsync(ids[k.FirstCustomer], new AddressInput { Kind = AddressKind.Billing, Name = k.FirstCustomer, Addition = "Buchhaltung", Street = "Am Kaiserkai 10", PostalCode = "20457", City = "Hamburg" }, ct: ct);
        await addresses.SaveAsync(ids[CafeElbblick], new AddressInput { Kind = AddressKind.Shipping, Name = "Anlieferung Hof", Street = "Elbchaussee 209", PostalCode = "22605", City = "Hamburg" }, ct: ct);
        await notes.AddAsync(ids[CafeElbblick], new NoteInput { Kind = NoteKind.Call, Text = "Jule Martens fragt nach Beschallung f\u00fcr Gastraum und H\u00f6recke; Angebot bis Freitag." }, ct);
    }

    private static IEnumerable<ContactInput> Contacts(string firstCustomer) =>
    [
        Company(firstCustomer, "Am Kaiserkai 12", "20457", "Hamburg", "DE", customer: true, group: "a", industry: "gastronomie") with { VatId = "DE287113290", Email = "einkauf@hafenblick.example", PaymentTermDays = 14 },
        Company("Nordlicht Audio GmbH", "Hafenstra\u00dfe 4", "28217", "Bremen", "DE", customer: true, supplier: true, group: "haendler", industry: "handel") with
        {
            VatId = "DE811569863", Iban = "DE89 3704 0044 0532 0130 00", Email = "info@nordlicht-audio.example", PaymentTermDays = 30,
        },
        Company("Elektro Petersen OHG", "Holtenauer Stra\u00dfe 88", "24105", "Kiel", "DE", supplier: true, industry: "handwerk") with { Email = "service@petersen.example" },
        Person("Jonas", "Weber", "Am Sande 5", "21335", "L\u00fcneburg", customer: true, group: "endkunde") with { Salutation = "herr", Email = "jonas.weber@mail.example" },
        Company("Studio Lumi\u00e8re SARL", "12 Rue Oberkampf", "75011", "Paris", "FR", customer: true, group: "b", industry: "dienstleistung") with
        {
            VatId = "FR41303265045", Language = "en", TaxCase = "intra-eu-supply", Email = "contact@studio-lumiere.example",
        },
        Company("Bergklang AG", "Bahnhofstrasse 21", "8001", "Z\u00fcrich", "CH", customer: true, group: "b", industry: "handel") with { TaxCase = "export", Email = "info@bergklang.example" },
        Company(CafeElbblick, "Elbchaussee 211", "22605", "Hamburg", "DE", customer: true, group: "gastronomie", industry: "gastronomie") with
        {
            Email = "hallo@cafe-elbblick.example", Phone = "040 8809 2211", Website = "cafe-elbblick.example", PaymentTermDays = 14,
        },
        Person("Jule", "Martens", null, null, null) with { Salutation = "frau", Email = "jule.martens@mail.example" },
        Company("Plattenladen Ottensen", "Ottenser Hauptstra\u00dfe 30", "22765", "Hamburg", "DE", customer: true, group: "haendler", industry: "handel"),
        Company("Kanzlei Brandt & Partner", "Neuer Wall 50", "20354", "Hamburg", "DE", customer: true, group: "c", industry: "dienstleistung"),
        Person("Ines", "Brandt", null, null, null) with { Salutation = "frau", Email = "ines.brandt@kanzlei-brandt.example" },
        Company("Tonstudio Wilhelmsburg e.K.", "Veringstra\u00dfe 70", "21107", "Hamburg", "DE", source: "messe") with { Status = ContactStatus.Lead },
        Company("HiFi-Versand S\u00fcd GmbH", "Landsberger Stra\u00dfe 101", "80339", "M\u00fcnchen", "DE", supplier: true, industry: "handel") with { PaymentTermDays = 30 },
        Person("Tom", "Hansen", null, null, null) with { Salutation = "herr" },
        Person("Thomas", "Brandt", "Osterstra\u00dfe 61", "20259", "Hamburg", customer: true, group: "endkunde") with { Salutation = "herr", Email = "thomas.brandt@mail.example" },
        Company("Praxis Dr. Albers", "Waitzstra\u00dfe 9", "22607", "Hamburg", "DE", customer: true, group: "c", industry: "dienstleistung") with { Email = "praxis@dr-albers.example", PaymentTermDays = 14 },
        Company("Hansebau Beispiel GmbH", "Kattrepelsbr\u00fccke 4", "20095", "Hamburg", "DE", customer: true, group: "b", industry: "handwerk") with
        {
            VatId = "DE811204735", TaxCase = "reverse-charge", Email = "rechnung@hansebau.example",
        },
    ];

    private static ContactInput Company(
        string name,
        string street,
        string postalCode,
        string city,
        string country,
        bool customer = false,
        bool supplier = false,
        string? group = null,
        string? industry = null,
        string? source = null) =>
        new()
        {
            Kind = ContactKind.Company, Name = name, Street = street, PostalCode = postalCode, City = city, Country = country, IsCustomer = customer,
            IsSupplier = supplier, Group = group, Industry = industry, Source = source,
        };

    private static ContactInput Person(string first, string last, string? street, string? postalCode, string? city, bool customer = false, string? group = null) =>
        new()
        {
            Kind = ContactKind.Person, FirstName = first, LastName = last, Street = street, PostalCode = postalCode, City = city, IsCustomer = customer,
            Group = group,
        };
}
