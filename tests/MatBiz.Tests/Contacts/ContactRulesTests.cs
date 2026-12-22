using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Contacts;

/// <summary>The rules of a contact at the service against a real database: each refusal names its field and its code.</summary>
[Collection(AppCollection.Name)]
public sealed class ContactRulesTests(BizFactory app)
{
    [DatabaseFact]
    public async Task Every_rule_names_its_field_and_code()
    {
        var company = await app.CreateCompanyAsync("Regeln " + ContactKit.Tag());
        var admin = TestActors.Admin(company.Id);
        Task Create(ContactInput input) => app.CreateContactAsync(admin, input);

        // the name: required, at most 200 characters; a person needs a last name
        Assert.Equal(("required", "Name"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company("  "))));
        Assert.Equal(("too_long", "Name"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company(new string('x', 201)))));
        Assert.Equal(("required", "LastName"), await ContactKit.RefusedAsync(() => Create(ContactKit.Person("Jule", " "))));

        // e-mail, web address, country code with two letters
        Assert.Equal(("invalid", "Email"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company("Mail") with { Email = "keine-adresse" })));
        Assert.Equal(("invalid", "InvoiceEmail"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company("Mail") with { InvoiceEmail = "a@b" })));
        Assert.Equal(("invalid", "Website"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company("Web") with { Website = "ftp://x y" })));
        Assert.Equal(("invalid", "Country"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company("Land") with { Country = "DEU" })));
        Assert.Equal(("invalid", "VatId"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company("USt") with { VatId = "123" })));
        Assert.Equal(("invalid", "Iban"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company("Bank") with { Iban = "DE00 1234" })));
        Assert.Equal(("invalid", "TaxCase"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company("Steuer") with { TaxCase = "frei-erfunden" })));

        // a value of a value list
        Assert.Equal(("not_in_list", "Industry"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company("Liste") with { Industry = "raumfahrt" })));
        Assert.Equal(("not_in_list", "Group"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company("Liste") with { Group = "z" })));
        var listed = await Create2(ContactKit.Company("Liste") with { Industry = "logistik", Group = "a", Salutation = null });
        Assert.Equal(("logistik", "a"), (listed.Industry, listed.Group));

        // the price group is a key too, not its label: the prices of an item name it
        Assert.Equal(("not_in_list", "PriceGroup"), await ContactKit.RefusedAsync(() => Create(ContactKit.Company("Liste") with { PriceGroup = "H\u00e4ndler" })));
        Assert.Equal("haendler", (await Create2(ContactKit.Company("Liste") with { PriceGroup = "haendler" })).PriceGroup);

        // the parent: never the contact itself, never one of its descendants
        var holding = await Create2(ContactKit.Company("Nordhafen Holding"));
        var logistics = await Create2(ContactKit.Company("Nordhafen Logistik") with { ParentId = holding.Id });
        var depot = await Create2(ContactKit.Company("Nordhafen Depot") with { ParentId = logistics.Id });
        Assert.Equal(holding.Id, logistics.ParentId);
        Assert.Equal(("parent_self", "ParentId"), await ContactKit.RefusedAsync(() => Update(holding, ContactKit.Company("Nordhafen Holding") with { ParentId = holding.Id })));
        Assert.Equal(("parent_descendant", "ParentId"), await ContactKit.RefusedAsync(() => Update(holding, ContactKit.Company("Nordhafen Holding") with { ParentId = depot.Id })));
        Assert.Equal(("parent_unknown", "ParentId"), await ContactKit.RefusedAsync(() => Update(holding, ContactKit.Company("Nordhafen Holding") with { ParentId = Guid.NewGuid() })));

        // writing needs the right
        Assert.Equal(("forbidden", (string?)null), await ContactKit.RefusedAsync(() => app.CreateContactAsync(TestActors.Person(company.Id, MatBiz.Contacts.ContactsModule.Read), ContactKit.Company("Ohne Recht"))));

        Task<ContactDto> Create2(ContactInput input) => app.CreateContactAsync(admin, input);
        Task Update(ContactDto contact, ContactInput input) => app.ContactsAsync(admin, c => c.UpdateAsync(contact.Id, input, contact.Revision));
    }

    [DatabaseFact]
    public async Task A_company_with_subsidiaries_stays_a_company()
    {
        var company = await app.CreateCompanyAsync("Tochterfirmen " + ContactKit.Tag());
        var admin = TestActors.Admin(company.Id);
        var holding = await app.CreateContactAsync(admin, ContactKit.Company("Holding"));
        var daughter = await app.CreateContactAsync(admin, ContactKit.Company("Tochter GmbH") with { ParentId = holding.Id });

        Assert.Equal(("kind_linked", "Kind"), await ContactKit.RefusedAsync(() => app.ContactsAsync(admin, c => c.UpdateAsync(holding.Id, ContactKit.Person("Jule", "X"), null))));

        // the subsidiary can still be saved; without it the company may become a person
        await app.ContactsAsync(admin, c => c.UpdateAsync(daughter.Id, ContactKit.Company("Tochter GmbH") with { ParentId = holding.Id }, null));
        await app.ContactsAsync(admin, c => c.UpdateAsync(daughter.Id, ContactKit.Company("Tochter GmbH"), null));
        Assert.Equal(ContactKind.Person, (await app.ContactsAsync(admin, c => c.UpdateAsync(holding.Id, ContactKit.Person("Jule", "X"), null))).Kind);
    }

    [DatabaseFact]
    public async Task Two_moves_at_once_make_no_circle_of_companies()
    {
        var company = await app.CreateCompanyAsync("Konzern " + ContactKit.Tag());
        var admin = TestActors.Admin(company.Id);
        for (var round = 0; round < 5; round++)
        {
            var a = await app.CreateContactAsync(admin, ContactKit.Company("A" + round));
            var b = await app.CreateContactAsync(admin, ContactKit.Company("B" + round));

            var results = await Task.WhenAll(MoveAsync(a, b), MoveAsync(b, a));

            Assert.Equal(["parent_descendant", null], results.OrderByDescending(r => r, StringComparer.Ordinal));
        }

        async Task<string?> MoveAsync(ContactDto contact, ContactDto parent)
        {
            try
            {
                await app.ContactsAsync(admin, c => c.UpdateAsync(contact.Id, ContactKit.Company(contact.Name) with { ParentId = parent.Id }, null));
                return null;
            }
            catch (MatBiz.Contracts.BizException ex)
            {
                return ex.Code;
            }
        }
    }

    [DatabaseFact]
    public async Task Values_are_stored_in_their_normal_form_and_a_person_gets_its_name()
    {
        var company = await app.CreateCompanyAsync("Formen " + ContactKit.Tag());
        var admin = TestActors.Admin(company.Id);

        var firm = await app.CreateContactAsync(admin, ContactKit.Company("  Hafen Logistik  ") with
        {
            Email = "Info@Hafen.Example", Website = "hafen.example", VatId = "de 123.456.789", Iban = "de89 3704 0044 0532 0130 00", Bic = "cobadeffxxx", Country = "",
        });
        Assert.Equal(("Hafen Logistik", "info@hafen.example", "https://hafen.example", "DE123456789"), (firm.Name, firm.Email, firm.Website, firm.VatId));
        Assert.Equal(("DE89370400440532013000", "COBADEFFXXX", "DE", true), (firm.Iban, firm.Bic, firm.Country, firm.IsBusiness));

        var person = await app.CreateContactAsync(admin, ContactKit.Person("Jule", "Martens") with { Title = "Dr.", IsCustomer = true });
        Assert.Equal(("Dr. Jule Martens", ContactKind.Person, false), (person.Name, person.Kind, person.IsBusiness));
    }

    [DatabaseFact]
    public async Task A_second_company_with_the_same_vat_id_or_name_and_postal_code_is_a_warning()
    {
        var company = await app.CreateCompanyAsync("Dubletten " + ContactKit.Tag());
        var admin = TestActors.Admin(company.Id);

        var first = await app.CreateContactAsync(admin, ContactKit.Company("Elbklang GmbH") with { VatId = "DE111111111", PostalCode = "20457" });
        Assert.Empty(first.Warnings);
        var sameVat = await app.CreateContactAsync(admin, ContactKit.Company("Anderer Name") with { VatId = "DE 111 111 111" });
        var sameName = await app.CreateContactAsync(admin, ContactKit.Company("elbklang gmbh") with { PostalCode = "20457" });
        var other = await app.CreateContactAsync(admin, ContactKit.Company("Elbklang GmbH") with { PostalCode = "80331" });

        Assert.Equal([ContactService.DuplicateSuspected], sameVat.Warnings);
        Assert.Equal([ContactService.DuplicateSuspected], sameName.Warnings);
        Assert.Empty(other.Warnings);
    }
}
