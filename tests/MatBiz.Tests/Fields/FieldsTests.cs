using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Fields;

/// <summary>
/// Value lists and custom fields against PostgreSQL (port of <c>CustomFieldsTests</c> of generation 2): through the services, the API of a test
/// module that carries custom values, the filters in the database and the definitions per company.
/// </summary>
public sealed class FieldsTests(FieldsFactory app) : IClassFixture<FieldsFactory>
{
    [DatabaseFact]
    public async Task Custom_fields_are_checked_and_kept()
    {
        var company = FieldsFactory.NewCompany();
        var admin = TestActors.Admin(company);

        // the list of the module, laid out on first use in the company
        var client = app.ClientAs(admin);
        var answers = await client.GetJsonAsync<LookupListDto>("/api/apps/v1/lookups/" + FieldsFactory.AnswerList);
        Assert.Equal(["yes", "no"], answers.Values.Select(v => v.Key));
        await app.AsAsync(admin, async sp =>
        {
            var lookups = sp.GetRequiredService<LookupService>();
            var industry = await lookups.SaveListAsync(new LookupListInput(null, "Branche"));
            Assert.Equal("custom.branche", industry.Key);
            foreach (var label in new[] { "Logistik", "Handel" })
            {
                await lookups.SaveValueAsync(industry.Key, new LookupValueInput(null, label));
            }

            var fields = sp.GetRequiredService<CustomFieldService>();
            await fields.SaveAsync(Input("Branche", CustomFieldType.Select) with { Key = "industry", LookupKey = "custom.branche", Required = true, SortOrder = 10 });
            await fields.SaveAsync(Input("Mitarbeiter", CustomFieldType.Number) with { Key = "employees", Section = "Gr\u00f6\u00dfe", SortOrder = 20 });
            await fields.SaveAsync(Input("Kunde seit", CustomFieldType.Date) with { Key = "since", SortOrder = 30 });
            await fields.SaveAsync(Input("Newsletter", CustomFieldType.Bool) with { Key = "newsletter", SortOrder = 40 });
            await fields.SaveAsync(Input("Vertriebspartner", CustomFieldType.Reference) with { Key = "partner", ReferenceType = FieldsFactory.ThingType, SortOrder = 50 });
        });
        await app.EnsureTablesAsync();

        // a required field and wrong values are refused, field by field
        var things = "/api/apps/v1/things/" + FieldsFactory.ThingType;
        using (var without = await client.PostJsonAsync(things, new { name = "Ohne Branche" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        }

        using (var wrong = await client.PostJsonAsync(things, new { name = "Falsche Branche", customFields = new { industry = "raumfahrt", employees = "viele" } }))
        {
            var problem = await wrong.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json);
            Assert.True(problem.GetProperty("errors").TryGetProperty("cf.industry", out var industryError));
            Assert.Equal("\u201eraumfahrt\u201c steht nicht in der Liste von \u201eBranche\u201c.", industryError[0].GetString());
            Assert.True(problem.GetProperty("errors").TryGetProperty("cf.employees", out _));
        }

        var partner = await client.PostJsonAsync<object, ThingDto>(things, new { name = "Hafenkontor Partner GmbH", customFields = new { industry = "handel" } });
        var created = await client.PostJsonAsync<object, ThingDto>(things, new
        {
            name = "Kranwerk Nord",
            customFields = new { industry = "logistik", employees = 120, since = "2024-03-01", newsletter = true, partner = new { id = partner.Id, label = "Hafenkontor Partner GmbH" } },
        });
        var values = created.CustomFields!.Value;
        Assert.Equal("logistik", values.GetProperty("industry").GetString());
        Assert.Equal(120m, values.GetProperty("employees").GetDecimal());
        Assert.Equal(partner.Id, values.GetProperty("partner").GetProperty("id").GetGuid());

        // an update without customFields keeps them; one with a field changes only that field
        using (var keep = await client.PutAsJsonAsync($"{things}/{created.Id}", new { name = "Kranwerk Nord GmbH" }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, keep.StatusCode);
        }

        using var change = await client.PutAsJsonAsync($"{things}/{created.Id}", new { name = "Kranwerk Nord GmbH", customFields = new { employees = 130 } }, PageKit.Json);
        var updated = (await change.Content.ReadFromJsonAsync<ThingDto>(PageKit.Json))!.CustomFields!.Value;
        Assert.Equal(130m, updated.GetProperty("employees").GetDecimal());
        Assert.Equal("logistik", updated.GetProperty("industry").GetString());
        Assert.Equal("2024-03-01", updated.GetProperty("since").GetString());

        // shown in the language of the one who acts, the reference as a link to the page of its record
        var json = updated.GetRawText();
        var shown = await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().DisplayAsync(FieldsFactory.ThingType, json));
        Assert.Contains(shown, v => v.Label == "Branche" && v.Text == "Logistik" && v.Section is null);
        Assert.Contains(shown, v => v.Label == "Mitarbeiter" && v.Text == "130" && v.Section == "Gr\u00f6\u00dfe");
        Assert.Contains(shown, v => v.Label == "Kunde seit" && v.Text == "01.03.2024");
        Assert.Contains(shown, v => v.Label == "Newsletter" && v.Text == "Ja");
        Assert.Contains(shown, v => v.Label == "Vertriebspartner" && v.Text == "Hafenkontor Partner GmbH" && v.Href == $"/fieldstest/Things?id={partner.Id}");
        var english = await app.AsAsync(admin with { Language = "en" }, sp => sp.GetRequiredService<ICustomFields>().DisplayAsync(FieldsFactory.ThingType, """{"employees":1234.5,"since":"2024-03-01","newsletter":false}"""));
        Assert.Contains(english, v => v.Label == "Mitarbeiter" && v.Text == "1,234.5");
        Assert.Contains(english, v => v.Label == "Newsletter" && v.Text == "No");

        // the form: the values of the record, or what was posted with its errors
        var form = await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().FormAsync(FieldsFactory.ThingType, json));
        // (the fields with a section first, those without under "More details" at the end)
        Assert.Equal(["employees", "industry", "since", "newsletter", "partner"], form.Fields.Select(f => f.Field.Key));
        var byKey = form.Fields.ToDictionary(f => f.Field.Key);
        Assert.Equal(("130", "logistik", "2024-03-01", "true"), (byKey["employees"].Value, byKey["industry"].Value, byKey["since"].Value, byKey["newsletter"].Value));
        Assert.Equal(["logistik", "handel"], byKey["industry"].Choices.Select(c => c.Key));
        Assert.Equal((partner.Id.ToString("D"), "Hafenkontor Partner GmbH"), (byKey["partner"].Value, byKey["partner"].ReferenceLabel));
        var posted = new Dictionary<string, string[]> { ["industry"] = ["raumfahrt"] };
        var refused = await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().FormAsync(FieldsFactory.ThingType, json, posted,
            new Dictionary<string, CustomFieldError> { ["industry"] = new("fields.Error.NotInList", ["raumfahrt", "Branche"]) }));
        var refusedIndustry = refused.Fields.Single(f => f.Field.Key == "industry");
        Assert.Equal(("raumfahrt", "\u201eraumfahrt\u201c steht nicht in der Liste von \u201eBranche\u201c."), (refusedIndustry.Value, refusedIndustry.Error));

        // a reference whose module is off keeps its label, the link is gone
        await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Kernel.Modules.ModuleSwitchService>().DisableAsync("fieldstest"));
        try
        {
            var off = await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().DisplayAsync(FieldsFactory.ThingType, json));
            Assert.Contains(off, v => v.Label == "Vertriebspartner" && v.Text == "Hafenkontor Partner GmbH" && v.Href is null);
        }
        finally
        {
            await app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Kernel.Modules.ModuleSwitchService>().EnableAsync("fieldstest", false));
        }
    }

    [DatabaseFact]
    public async Task Other_modules_carry_custom_fields_too()
    {
        var company = FieldsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        await app.AsAsync(admin, async sp =>
        {
            var fields = sp.GetRequiredService<CustomFieldService>();
            await fields.SaveAsync(Input("Rahmenvertrag", CustomFieldType.Text, FieldsFactory.SupplierType) with { Key = "contract", Required = true });
            await fields.SaveAsync(Input("Kommission", CustomFieldType.Bool, FieldsFactory.SupplierType) with { Key = "consignment" });
        });
        await app.EnsureTablesAsync();
        var client = app.ClientAs(admin);
        var suppliers = "/api/apps/v1/things/" + FieldsFactory.SupplierType;

        using (var without = await client.PostJsonAsync(suppliers, new { name = "Ohne Vertrag" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        }

        var supplier = await client.PostJsonAsync<object, ThingDto>(suppliers, new { name = "Mit Vertrag", customFields = new { contract = "RV-2027-04", consignment = true } });
        Assert.Equal("RV-2027-04", supplier.CustomFields!.Value.GetProperty("contract").GetString());
        Assert.True(supplier.CustomFields.Value.GetProperty("consignment").GetBoolean());

        // the fields of the other kind are not asked for
        var thing = await client.PostJsonAsync<object, ThingDto>("/api/apps/v1/things/" + FieldsFactory.ThingType, new { name = "Ein Ding" });
        Assert.Null(thing.CustomFields);
    }

    [DatabaseFact]
    public async Task A_list_starts_with_the_values_of_its_module_once()
    {
        var company = FieldsFactory.NewCompany();
        var english = (await app.CreateCompanyAsync("English " + company)).Id;
        await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlAsync(
            $"""UPDATE kernel."Company" SET "Language" = 'en' WHERE "Id" = {english}"""));
        var person = TestActors.Person(english);

        // two first reads at once lay the values out once, in the company's language
        var reads = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => app.AsAsync(person, sp => sp.GetRequiredService<ILookups>().ValuesAsync(FieldsFactory.AnswerList))));
        Assert.All(reads, r => Assert.Equal(["yes", "no"], r.Select(v => v.Key)));
        Assert.Equal(["Yes", "No"], reads[0].Select(v => v.Label));
        Assert.Equal("#1f6feb", reads[0][1].Color);
        Assert.Equal(2, await CountEntriesAsync(english, FieldsFactory.AnswerList));

        // from then on the list belongs to the company: a renamed value stays renamed
        await app.AsAsync(TestActors.Admin(english), sp => sp.GetRequiredService<LookupService>().SaveValueAsync(FieldsFactory.AnswerList, new LookupValueInput("yes", "Sure")));
        Assert.Equal("Sure", await app.AsAsync(person, sp => sp.GetRequiredService<ILookups>().LabelAsync(FieldsFactory.AnswerList, "yes")));
        Assert.Equal("unknown", await app.AsAsync(person, sp => sp.GetRequiredService<ILookups>().LabelAsync(FieldsFactory.AnswerList, "unknown")));
        Assert.Equal(2, await CountEntriesAsync(english, FieldsFactory.AnswerList));

        // a company without a row of its own starts in German
        Assert.Equal(["Ja", "Nein"], (await app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<ILookups>().ValuesAsync(FieldsFactory.AnswerList))).Select(v => v.Label));
    }

    [DatabaseFact]
    public async Task A_value_in_use_is_switched_off_not_deleted()
    {
        var company = FieldsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        await app.AsAsync(admin, sp => sp.GetRequiredService<CustomFieldService>().SaveAsync(
            Input("Antwort", CustomFieldType.Select) with { Key = "answer", LookupKey = FieldsFactory.AnswerList }));
        var thing = await app.ThingsAsync(admin, sp => sp.GetRequiredService<ThingService>().SaveAsync(FieldsFactory.ThingType, null, "Ding", new Dictionary<string, string[]> { ["answer"] = ["no"] }));

        var off = await app.AsAsync(admin, sp => sp.GetRequiredService<LookupService>().SetActiveAsync(FieldsFactory.AnswerList, "no", false));
        Assert.False(off.Active);

        // not offered any more …
        Assert.Equal(["yes"], (await app.AsAsync(admin, sp => sp.GetRequiredService<ILookups>().ValuesAsync(FieldsFactory.AnswerList))).Select(v => v.Key));
        Assert.Equal(["yes", "no"], (await app.AsAsync(admin, sp => sp.GetRequiredService<ILookups>().ValuesAsync(FieldsFactory.AnswerList, includeInactive: true))).Select(v => v.Key));
        var fresh = await app.ThingsAsync(admin, sp => sp.GetRequiredService<ThingService>().SaveAsync(FieldsFactory.ThingType, null, "Neu", new Dictionary<string, string[]>()));
        await Assert.ThrowsAsync<ThingFieldsException>(() => app.ThingsAsync(admin, sp => sp.GetRequiredService<ThingService>().SaveAsync(
            FieldsFactory.ThingType, fresh.Id, "Neu", new Dictionary<string, string[]> { ["answer"] = ["no"] })));

        // … but still shown and kept where it is used, also in the choices of that record's form
        var json = thing.CustomFields!.Value.GetRawText();
        Assert.Contains(await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().DisplayAsync(FieldsFactory.ThingType, json)), v => v.Text == "Nein");
        var form = await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().FormAsync(FieldsFactory.ThingType, json));
        Assert.Equal(["yes", "no"], form.Fields.Single().Choices.Select(c => c.Key));
        await app.ThingsAsync(admin, sp => sp.GetRequiredService<ThingService>().SaveAsync(FieldsFactory.ThingType, thing.Id, "Ding", new Dictionary<string, string[]> { ["answer"] = ["no"] }));

        // there is no way to delete a value: the row is still there, unchanged but for its state
        Assert.Equal(2, await CountEntriesAsync(company, FieldsFactory.AnswerList));
    }

    [DatabaseFact]
    public async Task A_filter_on_a_choice_and_on_yes_no_works_in_the_database()
    {
        var company = FieldsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        await app.AsAsync(admin, async sp =>
        {
            var fields = sp.GetRequiredService<CustomFieldService>();
            await fields.SaveAsync(Input("Antwort", CustomFieldType.Select) with { Key = "answer", LookupKey = FieldsFactory.AnswerList });
            await fields.SaveAsync(Input("Antworten", CustomFieldType.MultiSelect) with { Key = "answers", LookupKey = FieldsFactory.AnswerList });
            await fields.SaveAsync(Input("Newsletter", CustomFieldType.Bool) with { Key = "newsletter" });
            await fields.SaveAsync(Input("Notiz", CustomFieldType.Text) with { Key = "note" });
        });

        await SaveThingAsync(admin, "A", ["answer", "yes"], ["answers", "yes,no"], ["newsletter", "true"]);
        await SaveThingAsync(admin, "B", ["answer", "no"], ["answers", "no"], ["newsletter", "false"]);
        await SaveThingAsync(admin, "C");

        var filters = await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().FiltersAsync(FieldsFactory.ThingType));
        Assert.Equal(["cf-answer", "cf-answers", "cf-newsletter"], filters.Select(f => f.Name));
        Assert.Equal([("yes", "Ja"), ("no", "Nein")], filters[0].Options.Select(o => (o.Value, o.Label)));

        var counts = await app.ThingsAsync(admin, async sp =>
        {
            var things = sp.GetRequiredService<ThingService>();
            return (
                Yes: await things.CountAsync(FieldsFactory.ThingType, "cf-answer", "yes"),
                No: await things.CountAsync(FieldsFactory.ThingType, "cf-answer", "no"),
                AmongNo: await things.CountAsync(FieldsFactory.ThingType, "cf-answers", "no"),
                Newsletter: await things.CountAsync(FieldsFactory.ThingType, "cf-newsletter", "true"),
                NoNewsletter: await things.CountAsync(FieldsFactory.ThingType, "cf-newsletter", "false"),
                Nothing: await things.CountAsync(FieldsFactory.ThingType, "cf-answer", ""));
        });

        // "no" of yes/no also finds C, which has no value at all
        Assert.Equal((1, 1, 2, 1, 2, 3), counts);

        // a field that is switched off is no filter
        await app.AsAsync(admin, async sp =>
        {
            var fields = sp.GetRequiredService<CustomFieldService>();
            await fields.SetActiveAsync((await fields.FindAsync(FieldsFactory.ThingType, "newsletter"))!.Id, false);
        });
        Assert.DoesNotContain(await app.AsAsync(admin, sp => sp.GetRequiredService<ICustomFields>().FiltersAsync(FieldsFactory.ThingType)), f => f.Key == "newsletter");
    }

    [DatabaseFact]
    public async Task Ensure_twice_adds_nothing_twice_and_keeps_the_changes_of_the_company()
    {
        var company = FieldsFactory.NewCompany();
        var system = TestActors.System(company);
        LookupValueInput[] values = [new("ok", "Gut"), new("worn", "Gebraucht"), new(null, "Defekt")];
        var field = Input("Zustand", CustomFieldType.Select) with { LookupKey = "custom.zustand", Section = "Ware" };

        Assert.Equal(3, await app.AsAsync(system, sp => sp.GetRequiredService<LookupService>().EnsureAsync("custom.zustand", values, "Zustand")));
        var first = await app.AsAsync(system, sp => sp.GetRequiredService<CustomFieldService>().EnsureAsync(FieldsFactory.ThingType, field));
        Assert.Equal("zustand", first.Key);

        // the company changes what the edition laid out
        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            await sp.GetRequiredService<LookupService>().SaveValueAsync("custom.zustand", new LookupValueInput("ok", "Wie neu", Active: false));
            await sp.GetRequiredService<CustomFieldService>().SaveAsync(field with { Id = first.Id, Label = "Zustand der Ware", Section = null, Active = false });
        });

        // the edition again: nothing doubled, nothing overwritten; only what is new comes
        Assert.Equal(1, await app.AsAsync(system, sp => sp.GetRequiredService<LookupService>().EnsureAsync("custom.zustand", [.. values, new("spare", "Ersatzteil")], "Anders")));
        var second = await app.AsAsync(system, sp => sp.GetRequiredService<CustomFieldService>().EnsureAsync(FieldsFactory.ThingType, field));
        Assert.Equal((first.Id, "Zustand der Ware", null, false), (second.Id, second.Label, second.Section, second.Active));

        var list = await app.AsAsync(system, sp => sp.GetRequiredService<LookupService>().GetListAsync("custom.zustand"));
        Assert.Equal("Zustand", list!.Label);
        Assert.Equal(["ok", "worn", "defekt", "spare"], list.Values.Select(v => v.Key));
        Assert.Equal(("Wie neu", false), (list.Values[0].Label, list.Values[0].Active));
        Assert.Single(await app.AsAsync(system, sp => sp.GetRequiredService<CustomFieldService>().ListAsync(FieldsFactory.ThingType)));

        // a list of the module: its values first, then what the edition adds
        Assert.Equal(1, await app.AsAsync(system, sp => sp.GetRequiredService<LookupService>().EnsureAsync(FieldsFactory.AnswerList, [new("yes", "Doch"), new("maybe", "Vielleicht")])));
        Assert.Equal([("yes", "Ja"), ("no", "Nein"), ("maybe", "Vielleicht")],
            (await app.AsAsync(system, sp => sp.GetRequiredService<ILookups>().ValuesAsync(FieldsFactory.AnswerList))).Select(v => (v.Key, v.Label)));
    }

    [DatabaseFact]
    public async Task Another_company_sees_neither_fields_nor_values()
    {
        var mine = FieldsFactory.NewCompany();
        var other = FieldsFactory.NewCompany();
        await app.AsAsync(TestActors.Admin(mine), async sp =>
        {
            var list = await sp.GetRequiredService<LookupService>().SaveListAsync(new LookupListInput(null, "Geheim"));
            await sp.GetRequiredService<LookupService>().SaveValueAsync(list.Key, new LookupValueInput(null, "Nur hier"));
            await sp.GetRequiredService<LookupService>().SaveValueAsync(FieldsFactory.AnswerList, new LookupValueInput(null, "Vielleicht"));
            await sp.GetRequiredService<CustomFieldService>().SaveAsync(Input("Geheimes Feld", CustomFieldType.Select) with { LookupKey = list.Key });
        });
        var field = (await app.AsAsync(TestActors.Admin(mine), sp => sp.GetRequiredService<CustomFieldService>().ListAsync(FieldsFactory.ThingType))).Single();

        var theirs = TestActors.Admin(other);
        await app.AsAsync(theirs, async sp =>
        {
            Assert.Empty(await sp.GetRequiredService<ICustomFields>().FieldsAsync(FieldsFactory.ThingType, includeInactive: true));
            Assert.Null(await sp.GetRequiredService<CustomFieldService>().GetAsync(field.Id));
            Assert.Null(await sp.GetRequiredService<LookupService>().GetListAsync("custom.geheim"));
            Assert.DoesNotContain(await sp.GetRequiredService<LookupService>().ListsAsync(), l => l.IsOwn);
            Assert.Empty(await sp.GetRequiredService<ILookups>().ValuesAsync("custom.geheim", true));
            Assert.Equal(["yes", "no"], (await sp.GetRequiredService<ILookups>().ValuesAsync(FieldsFactory.AnswerList, true)).Select(v => v.Key));
            Assert.Equal("not_found", (await Assert.ThrowsAsync<BizException>(() =>
                sp.GetRequiredService<CustomFieldService>().SaveAsync(Input("X", CustomFieldType.Text) with { Id = field.Id }))).Code);
            Assert.Equal("not_found", (await Assert.ThrowsAsync<BizException>(() =>
                sp.GetRequiredService<LookupService>().SaveValueAsync("custom.geheim", new LookupValueInput(null, "Eingeschmuggelt")))).Code);
        });

        // the same through the API and the pages
        var client = app.ClientAs(theirs);
        Assert.Empty(await client.GetJsonAsync<CustomFieldDto[]>("/api/apps/v1/fields/" + FieldsFactory.ThingType));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/api/apps/v1/lookups/custom.geheim", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"/Settings/Fields/Edit?type={FieldsFactory.ThingType}&id={field.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/Settings/Lookups/List?list=custom.geheim", UriKind.Relative))).StatusCode);
    }

    [DatabaseFact]
    public async Task The_type_of_a_field_cannot_change_through_page_or_api()
    {
        var company = FieldsFactory.NewCompany();
        var admin = TestActors.Admin(company);
        var field = await app.AsAsync(admin, sp => sp.GetRequiredService<CustomFieldService>().SaveAsync(Input("Seriennummer", CustomFieldType.Text)));
        var client = app.ClientAs(admin);

        // the API: 409 type_fixed at the field Type; the key stays whatever is sent
        using (var api = await client.PutAsJsonAsync($"/api/apps/v1/fields/{FieldsFactory.ThingType}/{field.Key}", new { label = "Seriennummer", type = "Number" }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Conflict, api.StatusCode);
            var problem = await api.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json);
            Assert.Equal(("type_fixed", "Type"), (problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        using (var renamed = await client.PutAsJsonAsync($"/api/apps/v1/fields/{FieldsFactory.ThingType}/{field.Key}", new { label = "Serien-Nr.", type = "Text", key = "other" }, PageKit.Json))
        {
            var saved = await renamed.Content.ReadFromJsonAsync<CustomFieldDto>(PageKit.Json);
            Assert.Equal(("seriennummer", "Serien-Nr.", CustomFieldType.Text), (saved!.Key, saved.Label, saved.Type));
        }

        // the page: the error stands at the field, nothing changed
        var edit = $"/Settings/Fields/Edit?type={FieldsFactory.ThingType}&id={field.Id}";
        using (var page = await client.PostFormAsync(edit, new Dictionary<string, string>
               {
                   ["type"] = FieldsFactory.ThingType, ["Id"] = field.Id.ToString(), ["Label"] = "Seriennummer", ["FieldType"] = "Bool", ["Active"] = "true",
               }))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Contains("Die Art eines Feldes l\u00e4sst sich nach dem Anlegen nicht \u00e4ndern.", WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        Assert.Equal(CustomFieldType.Text, (await app.AsAsync(admin, sp => sp.GetRequiredService<CustomFieldService>().GetAsync(field.Id)))!.Type);

        // a new field with a taken key is a conflict too; an unknown kind of record has no fields
        using (var taken = await client.PostJsonAsync($"/api/apps/v1/fields/{FieldsFactory.ThingType}", new { label = "Seriennummer", type = "Text" }))
        {
            Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/api/apps/v1/fields/nobody.thing", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/api/apps/v1/fields/{FieldsFactory.ThingType}/missing", new { label = "X", type = "Text" }, PageKit.Json)).StatusCode);
    }

    [DatabaseFact]
    public async Task Reading_needs_a_company_changing_needs_the_right()
    {
        var company = FieldsFactory.NewCompany();
        var reader = TestActors.Person(company);

        // every member reads definitions and values (the client builds its forms from them)
        var client = app.ClientAs(reader);
        Assert.Contains(await client.GetJsonAsync<CustomFieldTargetDto[]>("/api/apps/v1/fields"), t => t.Type == FieldsFactory.ThingType);
        Assert.Contains(await client.GetJsonAsync<LookupListDto[]>("/api/apps/v1/lookups"), l => l.Key == FieldsFactory.AnswerList);

        // changing needs the right: the API answers 403, the pages too
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostJsonAsync("/api/apps/v1/lookups/" + FieldsFactory.AnswerList, new { label = "Vielleicht" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostJsonAsync($"/api/apps/v1/fields/{FieldsFactory.ThingType}", new { label = "X", type = "Text" })).StatusCode);
        foreach (var page in new[] { "/Settings/Fields", "/Settings/Lookups", "/Settings/Lookups/List", $"/Settings/Fields/Edit?type={FieldsFactory.ThingType}" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(new Uri(page, UriKind.Relative))).StatusCode);
        }

        // with the right it works
        var lookups = app.ClientAs(TestActors.Person(company, KernelRights.LookupsManage));
        using (var added = await lookups.PostJsonAsync("/api/apps/v1/lookups/" + FieldsFactory.AnswerList, new { label = "Vielleicht", color = "#ABC" }))
        {
            Assert.Equal(HttpStatusCode.Created, added.StatusCode);
            var value = await added.Content.ReadFromJsonAsync<LookupValueDto>(PageKit.Json);
            Assert.Equal(("vielleicht", "#abc", 30), (value!.Key, value.Color, value.SortOrder));
        }

        using (var changed = await lookups.PutAsJsonAsync($"/api/apps/v1/lookups/{FieldsFactory.AnswerList}/vielleicht", new { label = "Kann sein", active = false }, PageKit.Json))
        {
            var value = await changed.Content.ReadFromJsonAsync<LookupValueDto>(PageKit.Json);
            Assert.Equal(("vielleicht", "Kann sein", false, 30), (value!.Key, value.Label, value.Active, value.SortOrder));
        }

        using (var bad = await lookups.PostJsonAsync("/api/apps/v1/lookups/" + FieldsFactory.AnswerList, new { label = "Rot", color = "red" }))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
            Assert.Equal("Color", (await bad.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json)).GetProperty("field").GetString());
        }

        var fields = app.ClientAs(TestActors.Person(company, KernelRights.FieldsManage));
        Assert.Equal(HttpStatusCode.Created, (await fields.PostJsonAsync($"/api/apps/v1/fields/{FieldsFactory.ThingType}", new { label = "Farbe", type = "Text" })).StatusCode);

        // without a company: 404
        var nobody = app.ClientAs(TestActors.Member(TestActors.PersonId + 9_000_000));
        Assert.Equal(HttpStatusCode.NotFound, (await nobody.GetAsync(new Uri("/api/apps/v1/lookups", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await nobody.GetAsync(new Uri("/Settings/Lookups", UriKind.Relative))).StatusCode);
    }

    private static CustomFieldInput Input(string label, CustomFieldType type, string recordType = FieldsFactory.ThingType) =>
        new() { RecordType = recordType, Label = label, Type = type };

    private Task<ThingDto> SaveThingAsync(BizActor actor, string name, params string[][] values) =>
        app.ThingsAsync(actor, sp => sp.GetRequiredService<ThingService>().SaveAsync(
            FieldsFactory.ThingType, null, name, values.ToDictionary(v => v[0], v => new[] { v[1] })));

    private Task<int> CountEntriesAsync(long company, string list) =>
        app.AsAsync(TestActors.System(company), sp => sp.GetRequiredService<KernelDbContext>().Set<LookupEntry>().CountAsync(e => e.ListKey == list));
}
