using System.Globalization;
using System.Net;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents.Editing;

/// <summary>The list of a document type (filters, search, saved views) and the view of a document (chain, actions, a reason), V-05.</summary>
[Collection(EditorCollection.Name)]
public sealed class DocumentListTests(EditorFactory app)
{
    private const string List = "/sample/Notes";

    [DatabaseFact]
    public async Task The_list_filters_by_state_searches_number_and_contact_and_keeps_views()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var first = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup()));
        var issued = await app.DocsAsync(admin, d => d.TransitionAsync(first.Id, "issue", first.Revision));
        var other = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with
        {
            Contact = new DocumentPartyDto { Name = "Plattenladen Ottensen", Country = "DE" },
        }));

        using var client = app.ClientAs(admin);
        var all = await client.AssertPageAsync(List);
        Assert.Contains(issued.Number!, all, StringComparison.Ordinal);
        Assert.Contains("Plattenladen Ottensen", all, StringComparison.Ordinal);
        Assert.Contains("/sample/Notes/Edit?id=" + other.Id, all, StringComparison.Ordinal); // a draft opens in the editor
        Assert.Contains("/sample/Notes/Details?id=" + issued.Id, all, StringComparison.Ordinal);

        var open = await client.AssertPageAsync(List + "?state=open");
        Assert.Contains(issued.Number!, open, StringComparison.Ordinal);
        Assert.DoesNotContain("Plattenladen Ottensen", open, StringComparison.Ordinal);

        var byNumber = await client.AssertPageAsync(List + "?q=" + Uri.EscapeDataString(issued.Number!));
        Assert.DoesNotContain("Plattenladen Ottensen", byNumber, StringComparison.Ordinal);
        var byContact = await client.AssertPageAsync(List + "?q=Plattenladen");
        Assert.Contains("Plattenladen Ottensen", byContact, StringComparison.Ordinal);
        Assert.DoesNotContain(issued.Number!, byContact, StringComparison.Ordinal);

        // the list is known to the saved views under the id of the type; a view keeps the filter
        var view = await app.AsAsync(admin, async sp =>
        {
            var link = await sp.GetRequiredService<ListCatalog>().FindAsync(DocumentLists.ListId(SampleModule.DocumentNote));
            Assert.Equal(List, link!.Href);
            return await sp.GetRequiredService<SavedViewService>().SaveAsync(new SavedViewInput(null, DocumentLists.ListId(SampleModule.DocumentNote), "Offene", new Dictionary<string, string> { [DocumentLists.StateFilter] = "open" }));
        });
        var saved = await client.AssertPageAsync(List + "?view=" + view.Id);
        Assert.Contains(issued.Number!, saved, StringComparison.Ordinal);
        Assert.DoesNotContain("Plattenladen Ottensen", saved, StringComparison.Ordinal);
        Assert.Contains("Offene", saved, StringComparison.Ordinal);

        // the period and the order come from the list request
        var query = DocumentLists.Query(
            SampleModule.DocumentNote,
            new ListRequest { Filters = new Dictionary<string, string> { [DocumentLists.PeriodFilter] = "last-month" }, Sort = DocumentSorts.Gross, Descending = false },
            DocumentLists.Definition(new DocumentTypeDto { Id = SampleModule.DocumentNote, ModuleId = "sample", ApiSegment = "x", Name = "x", Title = "x" }, "de"),
            new DateOnly(2026, 3, 15));
        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), DocumentSorts.Gross, false), (query.From, query.To, query.Sort, query.Descending));
    }

    [DatabaseFact]
    public async Task A_view_keeps_the_contact_and_an_unknown_contact_shows_nothing()
    {
        // V-05-logic-12: a saved view lost the contact, and an unknown contact showed the documents of all
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var (north, south) = (Guid.NewGuid(), Guid.NewGuid());
        var address = new Contracts.Contacts.ContactAddressRef(null, null, "Lager", null, "Weg 1", "20095", "Hamburg", "DE", true);
        app.Probe.Contacts[north] = new Contracts.Contacts.ContactSnapshot(north, "K-41", "H\u00e4ndler Nord", null, null, null, null, true, null, null, null, null, null, null, null, address, address);
        app.Probe.Contacts[south] = new Contracts.Contacts.ContactSnapshot(south, "K-42", "H\u00e4ndler S\u00fcd", null, null, null, null, true, null, null, null, null, null, null, null, address, address);
        foreach (var (id, name) in new[] { (north, "H\u00e4ndler Nord"), (south, "H\u00e4ndler S\u00fcd") })
        {
            await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup() with { ContactId = id, Contact = new DocumentPartyDto { Name = name, Country = "DE" } }));
        }

        using var client = app.ClientAs(admin);
        var filtered = await client.AssertPageAsync(List + "?contact=" + north);
        Assert.Contains("H\u00e4ndler Nord", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("H\u00e4ndler S\u00fcd", filtered, StringComparison.Ordinal);

        // "Ansicht speichern" keeps the contact
        var edit = "/Views/Edit?list=" + Uri.EscapeDataString(DocumentLists.ListId(SampleModule.DocumentNote)) + "&contact=" + north;
        using var form = await client.GetAsync(new Uri(edit, UriKind.Relative));
        var fields = EditorForms.FormAt(await form.Content.ReadAsStringAsync(), "name=\"list\"");
        Assert.Equal(north.ToString("D"), fields["Query[contact]"]);
        fields["Name"] = "Nur Nord";
        using var saved = await client.PostFormAsync(edit, fields);
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var view = await client.AssertPageAsync(saved.Headers.Location!.ToString());
        Assert.Contains("H\u00e4ndler Nord", view, StringComparison.Ordinal);
        Assert.DoesNotContain("H\u00e4ndler S\u00fcd", view, StringComparison.Ordinal);

        // a contact nobody knows filters too: nothing, and it says so
        var unknown = await client.AssertPageAsync(List + "?contact=" + Guid.NewGuid());
        Assert.DoesNotContain("H\u00e4ndler", unknown, StringComparison.Ordinal);
        Assert.Contains("Unbekannter Kontakt", unknown, StringComparison.Ordinal);
    }
}

/// <summary>The view of a document (V-05): chain, the actions of its state, an action with a reason.</summary>
[Collection(EditorCollection.Name)]
public sealed class DocumentViewTests(EditorFactory app)
{
    [DatabaseFact]
    public async Task The_view_shows_the_chain_the_actions_of_the_state_and_asks_for_a_reason()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(SampleModule.DocumentNote, EditorFactory.Mockup()));
        var issued = await app.DocsAsync(admin, d => d.TransitionAsync(draft.Id, "issue", draft.Revision));
        var details = "/sample/Notes/Details?id=" + issued.Id;
        using var client = app.ClientAs(admin);

        // the actions of the state "open": finish, and withdraw with a field for the reason
        var page = await client.AssertPageAsync(details);
        Assert.Contains("data-action=\"finish\"", page, StringComparison.Ordinal);
        Assert.Contains("data-action=\"withdraw\"", page, StringComparison.Ordinal);
        Assert.Contains("id=\"reason-withdraw\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-action=\"issue\"", page, StringComparison.Ordinal);
        Assert.Contains("Dieser Beleg steht allein.", page, StringComparison.Ordinal);

        // without a reason the action is refused and the document stays
        string Revision(long r) => r.ToString(CultureInfo.InvariantCulture);
        using (var refused = await client.PostFormAsync(details, new Dictionary<string, string> { ["action"] = "withdraw", ["revision"] = Revision(issued.Revision) }, details + "&handler=Action"))
        {
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("Gib einen Grund an.", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        Assert.Equal("open", (await app.DocsAsync(admin, d => d.GetAsync(issued.Id)))!.State);

        // a counter document is in the chain, with a link to its view
        var counter = await app.DocsAsync(admin, d => d.CreateCounterAsync(issued.Id, new CounterInput()));
        var withCounter = await client.AssertPageAsync(details);
        Assert.Contains("/sample/Notes/Details?id=" + counter.Id, withCounter, StringComparison.Ordinal);
        Assert.Contains("Gegenbelege", withCounter, StringComparison.Ordinal);

        // with a reason it is done
        using (var done = await client.PostFormAsync(details, new Dictionary<string, string> { ["action"] = "withdraw", ["revision"] = Revision(issued.Revision), ["reason"] = "Doppelt erfasst" }, details + "&handler=Action"))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        }

        var withdrawn = (await app.DocsAsync(admin, d => d.GetAsync(issued.Id)))!;
        Assert.Equal(("withdrawn", "Doppelt erfasst"), (withdrawn.State, withdrawn.StateReason));
        Assert.Contains("Doppelt erfasst", await client.AssertPageAsync(details), StringComparison.Ordinal);
    }
}
