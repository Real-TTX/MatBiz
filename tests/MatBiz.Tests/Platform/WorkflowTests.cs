using System.Text.Json;
using MatBiz.Modules.Tasks.Services;
using MatBiz.Sdk.Events;

namespace MatBiz.Tests.Platform;

public sealed class WorkflowTests
{
    private static EventEnvelope Envelope(string type, object data)
        => new(Guid.NewGuid(), type, 1, DateTime.UtcNow, 1, null, "crm", null, JsonSerializer.SerializeToElement(data, EventEnvelope.Json));

    [Fact]
    public void Templates_take_the_simple_fields_of_the_event()
    {
        var fields = WorkflowRunner.Fields(Envelope("crm.customer.created", new { id = 42, number = "K-00042", name = "Nordwind GmbH", creditLimit = 1500.5m, active = true, tags = new[] { "a" } }));
        Assert.Equal("Anruf bei Nordwind GmbH (K-00042)", WorkflowRunner.Render("Anruf bei {name} ({number})", fields));
        Assert.Equal("1500,5 ja crm.customer.created", WorkflowRunner.Render("{creditLimit} {active} {type}", fields));

        // An unknown field stays visible, so a mistake in the rule shows; lists are no fields.
        Assert.Equal("{unbekannt} {tags}", WorkflowRunner.Render("{unbekannt} {tags}", fields));
    }

    [Theory]
    [InlineData("crm.customer.created", "crm.customer")]
    [InlineData("products.product.deleted", "products.product")]
    [InlineData("platform.user.created", "platform.user")]
    [InlineData("seltsam", null)]
    public void The_record_of_an_event_is_its_type_without_the_last_part(string type, string? expected) => Assert.Equal(expected, References.TypeOfEvent(type));

    [Fact]
    public void Known_records_have_the_address_of_their_page()
    {
        Assert.Equal("/crm/Customers/Details?id=7", References.Href("crm.customer", 7));
        Assert.Null(References.Href("fremd.ding", 7));
        Assert.Null(References.Href("crm.customer", null));
    }
}
