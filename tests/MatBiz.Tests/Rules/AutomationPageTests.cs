using System.Net;
using MatBiz.Automation;
using MatBiz.Automation.Business;
using MatBiz.Contracts.Automation;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rules;

/// <summary>The pages of the automation: the list, the form with its dry run and its secret, the protocol with "Erneut ausführen".</summary>
[Collection(AutomationCollection.Name)]
public sealed class AutomationPageTests(AutomationFactory app)
{
    [DatabaseFact]
    public async Task The_form_saves_a_rule_works_it_out_and_the_protocol_shows_its_run()
    {
        var company = await app.CompanyAsync("Regeln Seiten");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var empty = await client.AssertPageAsync("/automation", "Automatisierung");
        Assert.Contains("Noch keine Regeln", empty, StringComparison.Ordinal);

        // the empty list offers its button itself: nothing beside the title
        Assert.DoesNotContain("id=\"rules-new\"", empty, StringComparison.Ordinal);
        var form = await client.AssertPageAsync("/automation/Edit");
        Assert.Contains("data-trigger-fields=\"sample.note.saved\"", form, StringComparison.Ordinal);
        Assert.Contains("data-action=\"webhook\"", form, StringComparison.Ordinal);

        // the field of a condition is a choice of the fields of the event, in words
        Assert.Contains("name=\"C0.Field@sample.note.saved\"", form, StringComparison.Ordinal);
        Assert.Contains(">Titel<", form, StringComparison.Ordinal);

        var fields = new Dictionary<string, string>
        {
            ["Name"] = "Notizen anrufen",
            ["EventType"] = AutomationFactory.NoteSaved,
            ["IsActive"] = "true",
            ["C0.Field@" + AutomationFactory.NoteSaved] = "title",
            ["C0.Operator"] = "Contains",
            ["C0.Value"] = "Werft",
            ["A0.Id"] = "todo",
            ["A0.todo.title"] = "Anruf zu {title}",
            ["A0.todo.dueInDays"] = "2",
            ["A1.Id"] = "webhook",
            ["A1.webhook.url"] = "https://hooks.test/page",
            ["A2.Id"] = ProbeAction.ActionId,
        };

        // the dry run saves nothing
        using (var dry = await client.PostFormAsync("/automation/Edit", fields, "/automation/Edit?handler=DryRun"))
        {
            var html = WebUtility.HtmlDecode(await dry.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
            Assert.Contains("id=\"dry-run\"", html, StringComparison.Ordinal);
            Assert.Contains("data-dry-matches=\"false\"", html, StringComparison.Ordinal);
            Assert.Contains("Anruf zu text", html, StringComparison.Ordinal);

            // "Anlegen" after the dry run saves (the address of the answer carries ?handler=DryRun)
            Assert.Contains("action=\"/automation/Edit\"", html, StringComparison.Ordinal);

            // the result comes first, in sight without scrolling (look-6)
            Assert.True(html.IndexOf("id=\"dry-run\"", StringComparison.Ordinal) < html.IndexOf("id=\"rule-form\"", StringComparison.Ordinal));
        }

        Assert.Empty((await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().ListAsync(new RuleQuery()))).Items);

        // saved with a webhook: the secret shows once, on this answer
        string secretPage;
        using (var saved = await client.PostFormAsync("/automation/Edit", fields))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            secretPage = WebUtility.HtmlDecode(await saved.Content.ReadAsStringAsync());
        }

        Assert.Contains("id=\"rule-secrets\"", secretPage, StringComparison.Ordinal);
        Assert.Contains("whsec_", secretPage, StringComparison.Ordinal);
        var rule = Assert.Single((await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().ListAsync(new RuleQuery()))).Items);
        Assert.Equal(3, rule.Actions.Count);
        Assert.Equal("title", Assert.Single(rule.Conditions).Field);
        var edit = await client.AssertPageAsync($"/automation/Edit?id={rule.Id}", "Notizen anrufen");
        Assert.DoesNotContain("whsec_", edit, StringComparison.Ordinal);

        // a mistake shows at its field
        using (var wrong = await client.PostFormAsync($"/automation/Edit?id={rule.Id}", new Dictionary<string, string>(fields) { ["Id"] = rule.Id.ToString(), ["Revision"] = rule.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture), ["A1.webhook.url"] = "ftp://x" }))
        {
            var html = WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
            Assert.Contains("Bitte eine Adresse mit http oder https.", html, StringComparison.Ordinal);
        }

        // a step fails: the run is in the protocol as failed (the event in words) and can run again by hand
        app.Probe.Fail = 1;
        await app.NoteAsync(company, "Werft Kranich");
        await app.DeliverAsync();
        var list = await client.AssertPageAsync("/automation");
        Assert.Contains("Notizen anrufen", list, StringComparison.Ordinal);
        Assert.Contains("id=\"rules-new\"", list, StringComparison.Ordinal);
        Assert.Contains("1 Lauf", list, StringComparison.Ordinal);
        Assert.Contains("class=\"mat-table__actions\"", list, StringComparison.Ordinal);
        var runs = await client.AssertPageAsync("/automation/Runs");
        Assert.Contains("data-run-status=\"Failed\"", runs, StringComparison.Ordinal);
        Assert.Contains("Beispielmodul: Eine Notiz wurde gespeichert.", runs, StringComparison.Ordinal);
        var run = Assert.Single((await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleRunService>().ListAsync(new RunQuery()))).Items);
        using (var retry = await client.PostFormAsync($"/automation/Runs?id={run.Id}", new Dictionary<string, string> { ["Id"] = run.Id.ToString() }, "/automation/Runs?handler=Retry"))
        {
            Assert.Equal(HttpStatusCode.Redirect, retry.StatusCode);
        }

        await app.SendHooksAsync();
        var shown = await client.AssertPageAsync($"/automation/Runs?id={run.Id}");
        Assert.Contains("id=\"run\"", shown, StringComparison.Ordinal);
        Assert.Contains("data-run-status=\"Done\"", shown, StringComparison.Ordinal);
        Assert.Contains("data-delivery=\"Delivered\"", shown, StringComparison.Ordinal);

        // the steps in words: the number inside, the task by its title, never its key (look-3, look-4, look-5)
        Assert.Contains("2 Versuche", shown, StringComparison.Ordinal);
        Assert.Contains("1. Aufgabe anlegen", shown, StringComparison.Ordinal);
        Assert.Contains("Anruf zu Werft Kranich", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("automation.rule:", shown, StringComparison.Ordinal);

        // without the right to read, the pages say 403
        var other = app.ClientAs(TestActors.Person(company.Id));
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(new Uri("/automation", UriKind.Relative))).StatusCode);
    }

    [DatabaseFact]
    public async Task Saving_a_rule_that_was_deleted_says_so()
    {
        // E-14-security-9: the form keeps its input and says the rule is gone, instead of an error page
        var company = await app.CompanyAsync("Regeln Weg");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var rule = (await app.RuleAsync(company, AutomationFactory.TodoRule("Gleich weg"))).Rule;
        await client.AssertPageAsync($"/automation/Edit?id={rule.Id}", "Gleich weg");
        var token = await client.TokenAsync($"/automation/Edit?id={rule.Id}");
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().DeleteAsync(rule.Id));

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Id"] = rule.Id.ToString(),
            ["Revision"] = rule.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Name"] = "Gleich weg (neu)",
            ["EventType"] = AutomationFactory.NoteSaved,
            ["IsActive"] = "true",
            ["A0.Id"] = "todo",
            ["A0.todo.title"] = "Anruf",
        });
        using var saved = await client.PostAsync(new Uri($"/automation/Edit?id={rule.Id}", UriKind.Relative), content);
        var html = WebUtility.HtmlDecode(await saved.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Contains("Diese Regel gibt es nicht (mehr).", html, StringComparison.Ordinal);
        Assert.Contains("Gleich weg (neu)", html, StringComparison.Ordinal);
    }
}
