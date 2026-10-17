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
    public void Modules_declare_the_pages_of_their_records()
    {
        var registry = new MatBiz.Web.Platform.ModuleRegistry(
        [
            (new MatBiz.Web.Platform.PlatformCoreModule(), true, null), (new MatBiz.Modules.Crm.CrmModule(), false, null), (new MatBiz.Modules.Tasks.TasksModule(), false, null),
        ]);
        Assert.Equal("/crm/Customers/Details?id=7", registry.RecordPage("crm.customer")!.Href(7));
        Assert.Equal("Aufgabe", registry.RecordPage("tasks.task")!.Label);
        Assert.Null(registry.RecordPage("fremd.ding"));
    }

    [Fact]
    public void A_record_page_belongs_to_its_module_and_has_a_place_for_the_id()
    {
        Assert.Throws<ArgumentException>(() => new MatBiz.Sdk.Modules.ModuleBuilder(new MatBiz.Modules.Tasks.TasksModule()).RecordPage("crm.customer", "Kunde", "users", "/x?id={id}"));
        Assert.Throws<ArgumentException>(() => new MatBiz.Sdk.Modules.ModuleBuilder(new MatBiz.Modules.Tasks.TasksModule()).RecordPage("tasks.task", "Aufgabe", "x", "/tasks/Details"));
    }
}
