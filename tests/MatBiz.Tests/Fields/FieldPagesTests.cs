using System.Net;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Fields;
using MatBiz.Tests.Support;
using MatBiz.Web.Fields;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace MatBiz.Tests.Fields;

/// <summary>
/// The pages <c>/Settings/Lookups…</c> and <c>/Settings/Fields…</c> through the test door, the reading of a posted form and the partials
/// <c>_CustomFields</c> and <c>_CustomValues</c>.
/// </summary>
public sealed class FieldPagesTests(FieldsFactory app) : IClassFixture<FieldsFactory>
{
    [DatabaseFact]
    public async Task A_list_is_made_ordered_and_a_choice_field_takes_its_values()
    {
        var company = FieldsFactory.NewCompany();
        var client = app.ClientAs(TestActors.Person(company, KernelRights.LookupsManage, KernelRights.FieldsManage));

        // the lists: the module's and, after this, the company's own
        var lists = await client.AssertPageAsync("/Settings/Lookups", "Wertelisten");
        Assert.Contains("href=\"/Settings/Lookups/List?list=fieldstest.answer\"", lists, StringComparison.Ordinal);
        using (var created = await client.PostFormAsync("/Settings/Lookups/List", new Dictionary<string, string> { ["Label"] = "Zustand" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
            Assert.Equal("/Settings/Lookups/List?list=custom.zustand", created.Headers.Location?.OriginalString);
        }

        using (var twice = await client.PostFormAsync("/Settings/Lookups/List", new Dictionary<string, string> { ["Label"] = "Zustand" }))
        {
            Assert.Equal(HttpStatusCode.OK, twice.StatusCode);
            Assert.Contains("Den Schl\u00fcssel \u201ecustom.zustand\u201c gibt es hier schon.", WebUtility.HtmlDecode(await twice.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        // three values, each on its own page
        foreach (var label in new[] { "Neu", "Gebraucht", "Defekt" })
        {
            using var value = await client.PostFormAsync("/Settings/Lookups/Edit?list=custom.zustand", new Dictionary<string, string>
            {
                ["list"] = "custom.zustand", ["Label"] = label, ["Active"] = "true",
            });
            Assert.Equal(HttpStatusCode.Redirect, value.StatusCode);
        }

        var list = await client.AssertPageAsync("/Settings/Lookups/List?list=custom.zustand", "Zustand");
        Assert.Contains("data-reorder", list, StringComparison.Ordinal);
        Assert.True(list.IndexOf("Neu", StringComparison.Ordinal) < list.IndexOf("Defekt", StringComparison.Ordinal));

        // the order as the list was dropped: the hidden keys in their new places
        var token = await client.TokenAsync("/Settings/Lookups/List?list=custom.zustand");
        using (var body = new FormUrlEncodedContent(
               [
                   new("__RequestVerificationToken", token), new("list", "custom.zustand"),
                   new("Keys", "defekt"), new("Keys", "neu"), new("Keys", "gebraucht"),
               ]))
        using (var ordered = await client.PostAsync(new Uri("/Settings/Lookups/List?handler=Reorder", UriKind.Relative), body))
        {
            Assert.Equal(HttpStatusCode.Redirect, ordered.StatusCode);
        }

        var values = await app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<ILookups>().ValuesAsync("custom.zustand"));
        Assert.Equal([("defekt", 10), ("neu", 20), ("gebraucht", 30)], values.Select(v => (v.Key, v.SortOrder)));

        // rename a value and switch it off; the key stays
        using (var renamed = await client.PostFormAsync("/Settings/Lookups/Edit?list=custom.zustand&key=defekt", new Dictionary<string, string>
               {
                   ["list"] = "custom.zustand", ["key"] = "defekt", ["Label"] = "Kaputt", ["SortOrder"] = "10", ["Active"] = "false",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, renamed.StatusCode);
        }

        Assert.Equal(("defekt", "Kaputt", false), await app.AsAsync(TestActors.Person(company), async sp =>
        {
            var v = (await sp.GetRequiredService<ILookups>().ValuesAsync("custom.zustand", true))[0];
            return (v.Key, v.Label, v.Active);
        }));

        // a choice field for the test kind, from the page; a choice without a list is refused at its field
        var targets = await client.AssertPageAsync("/Settings/Fields", "Eigene Felder");
        Assert.Contains($"href=\"/Settings/Fields?type={FieldsFactory.ThingType}\"", targets, StringComparison.Ordinal);
        var edit = $"/Settings/Fields/Edit?type={FieldsFactory.ThingType}";
        var form = await client.AssertPageAsync(edit, "Neues Feld");
        Assert.Contains("value=\"custom.zustand\"", form, StringComparison.Ordinal);
        using (var noList = await client.PostFormAsync(edit, new Dictionary<string, string> { ["type"] = FieldsFactory.ThingType, ["Label"] = "Zustand", ["FieldType"] = "Select", ["Active"] = "true" }))
        {
            Assert.Equal(HttpStatusCode.OK, noList.StatusCode);
            Assert.Contains("Bitte w\u00e4hle die Werteliste, aus der das Feld sch\u00f6pft.", WebUtility.HtmlDecode(await noList.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var saved = await client.PostFormAsync(edit, new Dictionary<string, string>
               {
                   ["type"] = FieldsFactory.ThingType, ["Label"] = "Zustand", ["FieldType"] = "Select", ["LookupKey"] = "custom.zustand", ["Section"] = "Ware",
                   ["SortOrder"] = "10", ["Required"] = "true", ["Active"] = "true",
               }))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.Equal($"/Settings/Fields?type={FieldsFactory.ThingType}", saved.Headers.Location?.OriginalString);
        }

        var fields = await client.AssertPageAsync($"/Settings/Fields?type={FieldsFactory.ThingType}");
        Assert.Contains(">zustand<", fields, StringComparison.Ordinal);
        Assert.Contains("data-label=\"Art\">Auswahl<", fields, StringComparison.Ordinal);
        var field = (await app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<ICustomFields>().FieldsAsync(FieldsFactory.ThingType))).Single();
        Assert.Equal(("zustand", CustomFieldType.Select, "custom.zustand", "Ware", true), (field.Key, field.Type, field.LookupKey, field.Section, field.Required));

        // the page of the field shows the key and the kind as fixed
        var change = await client.AssertPageAsync($"{edit}&id={field.Id}", "Zustand");
        Assert.Contains("Die Art l\u00e4sst sich nach dem Anlegen nicht \u00e4ndern.", change, StringComparison.Ordinal);
        Assert.Contains("name=\"FieldType\" value=\"Select\"", change, StringComparison.Ordinal);

        // the form of a thing offers the active values only
        var choices = (await app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<ICustomFields>().FormAsync(FieldsFactory.ThingType, null))).Fields.Single().Choices;
        Assert.Equal(["neu", "gebraucht"], choices.Select(c => c.Key));
    }

    [DatabaseFact]
    public async Task A_list_of_a_module_cannot_be_renamed_and_unknown_pages_answer_404()
    {
        var company = FieldsFactory.NewCompany();
        var client = app.ClientAs(TestActors.Admin(company));

        var page = await client.AssertPageAsync("/Settings/Lookups/List?list=" + FieldsFactory.AnswerList);
        Assert.DoesNotContain("name=\"Label\"", page, StringComparison.Ordinal);
        using (var rename = await client.PostFormAsync("/Settings/Lookups/List?list=" + FieldsFactory.AnswerList,
                   new Dictionary<string, string> { ["list"] = FieldsFactory.AnswerList, ["Label"] = "Anders" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, rename.StatusCode);
        }

        foreach (var url in new[] { "/Settings/Fields?type=nobody.thing", "/Settings/Fields/Edit?type=nobody.thing", "/Settings/Lookups/List?list=custom.nichts", "/Settings/Lookups/Edit?list=custom.nichts", $"/Settings/Lookups/Edit?list={FieldsFactory.AnswerList}&key=nichts" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri(url, UriKind.Relative))).StatusCode);
        }
    }

    [Fact]
    public void A_posted_form_gives_its_custom_fields()
    {
        var form = new FormCollection(new Dictionary<string, StringValues>
        {
            ["Name"] = "Kranwerk",
            ["cf.industry"] = "logistik",
            ["cf.newsletter"] = new(["true", "false"]),
            ["cf.tags"] = "a,b",
            ["cf."] = "nothing",
        });

        var read = CustomFieldForm.Read(form);

        Assert.Equal(["industry", "newsletter", "tags"], read.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["true", "false"], read["newsletter"]);
    }

    [DatabaseFact]
    public async Task The_partials_draw_the_fields_in_their_sections_and_the_values()
    {
        var company = FieldsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        var partner = Guid.CreateVersion7();
        var (html, values) = await app.AsAsync(admin, async sp =>
        {
            var fields = sp.GetRequiredService<CustomFieldService>();
            await fields.SaveAsync(new CustomFieldInput { RecordType = FieldsFactory.ThingType, Label = "Antwort", Key = "answer", Type = CustomFieldType.Select, LookupKey = FieldsFactory.AnswerList, Required = true });
            await fields.SaveAsync(new CustomFieldInput { RecordType = FieldsFactory.ThingType, Label = "Mitarbeiter", Key = "employees", Type = CustomFieldType.Number, Section = "Gr\u00f6\u00dfe" });
            await fields.SaveAsync(new CustomFieldInput { RecordType = FieldsFactory.ThingType, Label = "Newsletter", Key = "newsletter", Type = CustomFieldType.Bool });
            await fields.SaveAsync(new CustomFieldInput { RecordType = FieldsFactory.ThingType, Label = "Partner", Key = "partner", Type = CustomFieldType.Reference, ReferenceType = FieldsFactory.ThingType });
            var json = $$$"""{"answer":"no","employees":12,"newsletter":true,"partner":{"id":"{{{partner}}}","label":"Hafenkontor"}}""";
            var custom = sp.GetRequiredService<ICustomFields>();
            var form = await custom.FormAsync(FieldsFactory.ThingType, json, errors: new Dictionary<string, CustomFieldError> { ["employees"] = new("fields.Error.Number", ["Mitarbeiter"]) });
            return (await RenderAsync(sp, "_CustomFields", form), await RenderAsync(sp, "_CustomValues", await custom.DisplayAsync(FieldsFactory.ThingType, json)));
        });

        Assert.Contains("data-custom-section=\"Gr\u00f6\u00dfe\"", html, StringComparison.Ordinal);
        Assert.Contains("Weitere Angaben", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("Gr\u00f6\u00dfe", StringComparison.Ordinal) < html.IndexOf("Weitere Angaben", StringComparison.Ordinal));
        foreach (var name in new[] { "cf.answer", "cf.employees", "cf.newsletter", "cf.partner" })
        {
            Assert.Contains($"name=\"{name}\"", html, StringComparison.Ordinal);
        }

        Assert.Contains("\u201eMitarbeiter\u201c ist keine Zahl.", html, StringComparison.Ordinal);
        Assert.Contains("data-source-url=\"/Search?handler=Records&type=fieldstest.thing\"", html, StringComparison.Ordinal);
        Assert.Contains("Hafenkontor", html, StringComparison.Ordinal);

        Assert.Contains("<dt>Antwort</dt>", values, StringComparison.Ordinal);
        Assert.Contains($"<a href=\"/fieldstest/Things?id={partner}\">Hafenkontor</a>", values, StringComparison.Ordinal);
        Assert.Contains("<dd>Ja</dd>", values, StringComparison.Ordinal);
        Assert.Contains("<dd>Nein</dd>", values, StringComparison.Ordinal);
    }

    /// <summary>Renders the partial <paramref name="name"/> of MatBiz.Web with <paramref name="model"/> in a request of its own.</summary>
    private static async Task<string> RenderAsync(IServiceProvider services, string name, object model)
    {
        var http = new DefaultHttpContext { RequestServices = services };
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var engine = services.GetRequiredService<ICompositeViewEngine>();
        var view = engine.FindView(action, name, isMainPage: false);
        if (!view.Success)
        {
            view = engine.GetView(null, $"/Pages/Shared/{name}.cshtml", isMainPage: false);
        }

        Assert.True(view.Success, $"The partial {name} is not found.");
        await using var writer = new StringWriter();
        var data = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = model };
        var context = new ViewContext(action, view.View, data, new TempDataDictionary(http, services.GetRequiredService<ITempDataProvider>()), writer, new HtmlHelperOptions());
        await view.View.RenderAsync(context);
        return System.Net.WebUtility.HtmlDecode(writer.ToString());
    }
}
