using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Contacts;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Contacts;

/// <summary>What other modules read of the contacts (<see cref="IContactReader"/>): snapshots for documents, suggestions, and nothing while the module is off.</summary>
[Collection(AppCollection.Name)]
public sealed class ContactReaderTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_snapshot_has_the_default_addresses_else_the_main_one_and_the_chosen_person()
    {
        var company = await app.CreateCompanyAsync("Momentaufnahme " + ContactKit.Tag());
        var admin = TestActors.Admin(company.Id);
        var cafe = await app.CreateContactAsync(admin, ContactKit.Company("Caf\u00e9 Elbblick") with
        {
            Street = "Elbchaussee 211", PostalCode = "22605", City = "Hamburg", Email = "hallo@cafe.example", VatId = "DE123456789", PaymentTermDays = 14, TaxCase = "taxable",
            BuyerReference = "04011000-1234512345-06", InvoiceEmail = "rechnung@cafe.example",
        });
        var jule = await app.CreateContactAsync(admin, ContactKit.Person("Jule", "Martens") with { Email = "jule@privat.example" });
        var tom = await app.CreateContactAsync(admin, ContactKit.Person("Tom", "Hansen"));

        Task<ContactSnapshot?> SnapshotAsync(Guid? person = null) =>
            app.AsAsync(admin, sp => sp.GetRequiredService<IContactReader>().SnapshotAsync(cafe.Id, person));

        // without further addresses both are the main address; without persons there is none
        var plain = await SnapshotAsync();
        Assert.NotNull(plain);
        Assert.Equal(("Elbchaussee 211", "22605", "Hamburg", "DE"), (plain.Billing.Street, plain.Billing.PostalCode, plain.Billing.City, plain.Billing.Country));
        Assert.Equal(plain.Billing, plain.Shipping);
        Assert.Null(plain.Billing.AppId);
        Assert.Null(plain.Person);
        Assert.Equal((cafe.Number, "Caf\u00e9 Elbblick", "DE123456789", 14, "taxable", true), (plain.Number, plain.Name, plain.VatId, plain.PaymentTermDays, plain.TaxCase, plain.IsBusiness));
        Assert.Equal(("04011000-1234512345-06", "rechnung@cafe.example", "hallo@cafe.example"), (plain.BuyerReference, plain.InvoiceEmail, plain.Email));

        // a shipping address as the default of its kind; two persons, Jule the main contact
        var shipping = await app.AsAsync(admin, sp => sp.GetRequiredService<AddressService>().SaveAsync(cafe.Id, new AddressInput { Kind = AddressKind.Shipping, Name = "Anlieferung", Street = "Elbchaussee 209", City = "Hamburg" }));
        await app.AsAsync(admin, sp => sp.GetRequiredService<AddressService>().SaveAsync(cafe.Id, new AddressInput { Kind = AddressKind.Shipping, Name = "Lager", City = "Wedel" }));
        await app.AsAsync(admin, sp => sp.GetRequiredService<ContactLinkService>().LinkAsync(new LinkInput { PersonId = jule.Id, CompanyId = cafe.Id, Position = "Inhaberin", Email = "jule@cafe.example", IsPrimary = true }));
        await app.AsAsync(admin, sp => sp.GetRequiredService<ContactLinkService>().LinkAsync(new LinkInput { PersonId = tom.Id, CompanyId = cafe.Id, Position = "Service", Email = "tom@cafe.example" }));

        var snapshot = await SnapshotAsync();
        Assert.NotNull(snapshot);
        Assert.Equal((shipping.Id, "Anlieferung", "Elbchaussee 209"), (snapshot.Shipping.AppId, snapshot.Shipping.Name, snapshot.Shipping.Street));
        Assert.Null(snapshot.Billing.AppId);
        Assert.Equal(("Jule Martens", "Inhaberin", "jule@cafe.example", true), (snapshot.Person?.Name, snapshot.Person?.Position, snapshot.Person?.Email, snapshot.Person?.IsPrimary));
        Assert.Equal("hallo@cafe.example", snapshot.Email);

        var chosen = await SnapshotAsync(tom.Id);
        Assert.Equal(("Tom Hansen", "tom@cafe.example"), (chosen?.Person?.Name, chosen?.Email));

        // the addresses: the main one first, then the default of a kind first
        var addresses = await app.AsAsync(admin, sp => sp.GetRequiredService<IContactReader>().AddressesAsync(cafe.Id));
        Assert.Equal([null, "Anlieferung", "Lager"], addresses.Select(a => a.AppId is null ? null : a.Name));
        var persons = await app.AsAsync(admin, sp => sp.GetRequiredService<IContactReader>().PersonsAsync(cafe.Id));
        Assert.Equal(["Jule Martens", "Tom Hansen"], persons.Select(p => p.Name));
    }

    [DatabaseFact]
    public async Task A_match_comes_first_by_vat_id_then_iban_then_name()
    {
        var company = await app.CreateCompanyAsync("Treffer " + ContactKit.Tag());
        var admin = TestActors.Admin(company.Id);
        var byName = await app.CreateContactAsync(admin, ContactKit.Company("Tonmeister Nord"));
        var byIban = await app.CreateContactAsync(admin, ContactKit.Company("Konto GmbH") with { Iban = "DE89370400440532013000" });
        var byVat = await app.CreateContactAsync(admin, ContactKit.Company("Steuer AG") with { VatId = "DE811569869", Iban = "DE89370400440532013000" });
        var containing = await app.CreateContactAsync(admin, ContactKit.Company("Die Tonmeister Nord Werkstatt"));

        var matches = await app.AsAsync(admin, sp => sp.GetRequiredService<IContactReader>().MatchAsync("de 811 569 869", "DE89 3704 0044 0532 0130 00", "tonmeister nord"));

        Assert.Equal([byVat.Id, byIban.Id, byName.Id, containing.Id], matches.Select(m => m.Contact.AppId));
        Assert.Equal([ContactMatch.ByVatId, ContactMatch.ByIban, ContactMatch.ByName, ContactMatch.ByName], matches.Select(m => m.By));
        Assert.Empty(await app.AsAsync(admin, sp => sp.GetRequiredService<IContactReader>().MatchAsync(null, null, "niemand")));
    }

    [DatabaseFact]
    public async Task Without_the_module_the_reader_is_not_available()
    {
        var company = await app.CreateCompanyAsync("Ohne Kontakte " + ContactKit.Tag());
        var admin = TestActors.Admin(company.Id);
        var cafe = await app.CreateContactAsync(admin, ContactKit.Company("Caf\u00e9 Elbblick"));
        var on = await app.AsAsync(admin, sp => Task.FromResult(sp.GetRequiredService<IContactReader>()));
        Assert.True(on.Available);

        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Contacts));
        var (available, type, found, searched) = await app.AsAsync(admin, async sp =>
        {
            var reader = sp.GetRequiredService<IContactReader>();
            return (reader.Available, reader.GetType(), await reader.FindAsync(cafe.Id), await reader.SearchAsync("Elbblick"));
        });

        Assert.False(available);
        Assert.Equal(typeof(NullContactReader), type);
        Assert.Null(found);
        Assert.Empty(searched);
    }
}
