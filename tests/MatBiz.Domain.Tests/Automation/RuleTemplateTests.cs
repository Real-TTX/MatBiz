using System.Text.Json;
using MatBiz.Domain.Automation;

namespace MatBiz.Domain.Tests.Automation;

/// <summary>The templates of a rule (port of generation 2's <c>WorkflowTests</c>).</summary>
public sealed class RuleTemplateTests
{
    private static RuleFields Fields(string type, object data, string language = "de") =>
        RuleFields.Of(type, JsonSerializer.SerializeToElement(data, new JsonSerializerOptions(JsonSerializerDefaults.Web)), language);

    [Fact]
    public void Templates_take_the_simple_fields_of_the_event()
    {
        var fields = Fields("contacts.contact.created", new { id = Guid.NewGuid(), number = "K-00042", name = "Nordwind GmbH", creditLimit = 1500.5m, active = true, tags = new[] { "a" }, address = new { city = "Kiel" }, note = (string?)null });
        Assert.Equal("Anruf bei Nordwind GmbH (K-00042)", RuleTemplate.Render("Anruf bei {name} ({number})", fields));
        Assert.Equal("1500,5 ja contacts.contact.created", RuleTemplate.Render("{creditLimit} {active} {type}", fields));

        // an unknown field stays visible, so a mistake in the rule shows; lists, objects and null are no fields
        Assert.Equal("{unbekannt} {tags} {address} {note}", RuleTemplate.Render("{unbekannt} {tags} {address} {note}", fields));

        // case does not matter, and the text around is trimmed
        Assert.Equal("Nordwind GmbH", RuleTemplate.Render("  {NAME} ", fields));
    }

    [Fact]
    public void Numbers_and_yes_or_no_follow_the_language_of_the_company()
    {
        var fields = Fields("invoicing.invoice.cancelled", new { total = 1234.5m, paid = false }, "en");
        Assert.Equal("1234.5 no", RuleTemplate.Render("{total} {paid}", fields));
        Assert.Equal("1234,5 nein", RuleTemplate.Render("{total} {paid}", Fields("x.y.z", new { total = 1234.5m, paid = false })));
    }

    [Fact]
    public void The_type_of_the_payload_never_hides_the_type_of_the_event()
    {
        var fields = Fields("contacts.contact.created", new { type = "Firma" });
        Assert.Equal("contacts.contact.created", fields["type"]);
    }

    [Fact]
    public void A_template_names_its_placeholders_once()
    {
        Assert.Equal(["name", "number"], RuleTemplate.Placeholders("{name} ({number}) {Name}"));
        Assert.Empty(RuleTemplate.Placeholders(null));
        Assert.Equal(string.Empty, RuleTemplate.Render(null, Fields("a.b.c", new { })));
    }
}
