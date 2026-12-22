using MatBiz.Contracts.Automation;
using MatBiz.Domain.Automation;
using MatBiz.Kernel.Texts;

namespace MatBiz.Automation.Business;

/// <summary>
/// The rules to start from: „Neuer Kunde: Begrüßungsanruf" and „Rechnung storniert: Rückfrage". Each is offered while the event it waits for is
/// there (its module is on); the texts come from the catalogue in the language of the one who asks.
/// </summary>
public static class RuleTemplates
{
    /// <summary>A new customer: a point "call to welcome" in three days.</summary>
    public const string Welcome = "welcome";

    /// <summary>A cancelled invoice: a point "ask why" for tomorrow.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>The event of a new contact (V-01).</summary>
    public const string ContactCreated = "contacts.contact.created";

    /// <summary>The event of a cancelled invoice (V-09).</summary>
    public const string InvoiceCancelled = "invoicing.invoice.cancelled";

    /// <summary>Every template in <paramref name="language"/>, whether its event is there or not.</summary>
    public static IReadOnlyList<RuleTemplateDto> All(string language) =>
    [
        new(
            Welcome,
            Text.In(language, "automation.Template.Welcome"),
            new RuleInput
            {
                Name = Text.In(language, "automation.Template.Welcome"),
                EventType = ContactCreated,
                Conditions = [new ConditionDto("isCustomer", ConditionOperator.Equals, "ja")],
                Actions =
                [
                    new ActionDto(TodoAction.ActionId, new Dictionary<string, string>
                    {
                        ["title"] = Text.In(language, "automation.Template.Welcome.Title"),
                        ["dueInDays"] = "3",
                    }),
                ],
            }),
        new(
            Cancelled,
            Text.In(language, "automation.Template.Cancelled"),
            new RuleInput
            {
                Name = Text.In(language, "automation.Template.Cancelled"),
                EventType = InvoiceCancelled,
                Actions =
                [
                    new ActionDto(TodoAction.ActionId, new Dictionary<string, string>
                    {
                        ["title"] = Text.In(language, "automation.Template.Cancelled.Title"),
                        ["text"] = Text.In(language, "automation.Template.Cancelled.Text"),
                        ["dueInDays"] = "1",
                    }),
                ],
            }),
    ];
}
