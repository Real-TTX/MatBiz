using System.Net;
using MatBiz.Contacts;
using MatBiz.Tests.Contacts;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Shell;

/// <summary>Whoever saves after the session ended signs in and is back at the record, not at an empty form.</summary>
[Collection(AppCollection.Name)]
public sealed class FormAddressTests(BizFactory app)
{
    [DatabaseFact]
    public async Task Saving_without_a_session_leads_back_to_the_record_after_the_sign_in()
    {
        await app.EnsureAdministratorAsync();
        var admin = TestActors.Admin((await app.CreateCompanyAsync("Adresse")).Id);
        var contact = await app.CreateContactAsync(admin, ContactKit.Company("Hotel Seeblick GmbH"));
        using var client = app.ClientAs(admin);
        await ComesBackAsync("/contacts/Edit?id=" + contact.Id);
        await ComesBackAsync("/Settings/Numbers/Edit?key=" + ContactsModule.NumberRange);

        // a new record has nothing to come back to: the address stays plain
        Assert.Equal("/contacts/Edit", await TargetAsync("/contacts/Edit"));

        async Task ComesBackAsync(string address)
        {
            var target = await TargetAsync(address);
            Assert.Equal(address, target);
            using var nobody = app.NewClient();
            using var content = new FormUrlEncodedContent([]);
            using var away = await nobody.PostAsync(new Uri(target, UriKind.Relative), content);
            Assert.Equal((HttpStatusCode.Redirect, "/Account/Login?returnUrl=" + Uri.EscapeDataString(address)), (away.StatusCode, away.Headers.Location?.OriginalString));
        }

        async Task<string> TargetAsync(string address) => PageKit.TargetOf(await client.AssertPageAsync(address), "class=\"mat-form\"", address);
    }
}
