using MatBiz.Contacts;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Records;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Contacts;

/// <summary>The contacts of the demo „Klangwerk" and the search over them.</summary>
public sealed class ContactsDemoTests
{
    [DatabaseFact]
    public async Task The_demo_has_cafe_elbblick_and_the_search_finds_it_only_with_the_right()
    {
        await using var app = new BizFactory();
        var seeder = app.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);

        // at least twelve contacts; Café Elbblick as in the mockup, with Jule Martens
        var all = await app.ContactsAsync(admin, c => c.ListAsync(new ContactQuery(PageSize: 100)));
        Assert.True(all.Total >= 12, $"{all.Total} contacts");
        var cafe = await app.ContactsAsync(admin, c => c.GetAsync(context.GetAppId("contacts." + ContactsDemo.CafeElbblick)));
        Assert.NotNull(cafe);
        Assert.Equal(("K-10057", "gastronomie", "Elbchaussee 211", "22605", "Hamburg"), (cafe.Number, cafe.Group, cafe.Street, cafe.PostalCode, cafe.City));
        var persons = await app.AsAsync(admin, sp => sp.GetRequiredService<ContactLinkService>().PersonsOfAsync(cafe.Id));
        Assert.Equal("Jule Martens", Assert.Single(persons).PersonName);

        // a supplier that is a customer too, a private customer, customers in France (with VAT id) and Switzerland
        Assert.Contains(all.Items, c => c.IsCustomer && c.IsSupplier);
        var people = await app.ContactsAsync(admin, c => c.ListAsync(new ContactQuery(Role: "customer", Kind: "person")));
        Assert.NotEmpty(people.Items);
        var france = Assert.Single(all.Items, c => c.Country == "FR");
        Assert.NotNull((await app.ContactsAsync(admin, c => c.GetAsync(france.Id)))?.VatId);
        Assert.Single(all.Items, c => c.Country == "CH" && c.IsCustomer);

        // the search finds it by name and by number, not without the right to read contacts
        var reader = TestActors.Person(context.CompanyId, ContactsModule.Read);
        foreach (var text in new[] { "Elbblick", "K-10057" })
        {
            var result = await app.AsAsync(reader, sp => sp.GetRequiredService<ISearch>().SearchAsync(text));
            var group = Assert.Single(result.Groups, g => g.Type == ContactsModule.ContactType);
            Assert.Equal(cafe.Id, Assert.Single(group.Items).Record.Id);
        }

        var without = await app.AsAsync(TestActors.Person(context.CompanyId), sp => sp.GetRequiredService<ISearch>().SearchAsync("Elbblick"));
        Assert.DoesNotContain(without.Groups, g => g.Type == ContactsModule.ContactType);

        // a second run changes nothing
        var again = await seeder.RunAsync();
        Assert.Equal(context.GetAppId("contacts." + ContactsDemo.CafeElbblick), again.GetAppId("contacts." + ContactsDemo.CafeElbblick));
        Assert.Equal(all.Total, (await app.ContactsAsync(admin, c => c.ListAsync(new ContactQuery(PageSize: 100)))).Total);
    }
}
