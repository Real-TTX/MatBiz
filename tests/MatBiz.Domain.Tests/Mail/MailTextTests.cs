using MatBiz.Domain.Mail;

namespace MatBiz.Domain.Tests.Mail;

public sealed class MailTextTests
{
    private static readonly Dictionary<string, string> Values = new()
    {
        ["Number"] = "RE-2026-0042",
        ["Customer"] = "Klangwerk HiFi GmbH",
    };

    [Fact]
    public void Placeholders_are_replaced()
    {
        var text = MailText.Render("Rechnung {Number} an {Customer}", Values);

        Assert.Equal("Rechnung RE-2026-0042 an Klangwerk HiFi GmbH", text);
    }

    [Fact]
    public void The_case_of_a_placeholder_does_not_matter()
    {
        Assert.Equal("RE-2026-0042 RE-2026-0042 RE-2026-0042", MailText.Render("{number} {NUMBER} {Number}", Values));
    }

    [Fact]
    public void An_unknown_placeholder_stays_and_is_reported()
    {
        const string template = "Rechnung {Number}, due am {DueDate} ({duedate}), {Amount}";

        Assert.Equal("Rechnung RE-2026-0042, due am {DueDate} ({duedate}), {Amount}", MailText.Render(template, Values));
        Assert.Equal(["DueDate", "Amount"], MailText.Unknown(template, Values.Keys));
        Assert.Empty(MailText.Unknown("{number} {customer}", Values.Keys));
    }

    [Fact]
    public void Braces_in_a_value_are_not_replaced_again()
    {
        var values = new Dictionary<string, string> { ["Customer"] = "{Number} & Co {Customer}", ["Number"] = "42" };

        Assert.Equal("42: {Number} & Co {Customer}", MailText.Render("{Number}: {Customer}", values));
    }

    [Fact]
    public void Text_without_placeholders_and_odd_braces_stay_as_they_are()
    {
        Assert.Equal("Hallo { Welt } {} {1} {", MailText.Render("Hallo { Welt } {} {1} {", Values));
        Assert.Equal(string.Empty, MailText.Render(string.Empty, Values));
        Assert.Equal(["Number", "Customer"], MailText.Names("{Number} {Customer} {number}"));
    }

    [Fact]
    public void Addresses_are_split_at_comma_and_semicolon()
    {
        Assert.Equal(["a@example.com", "b@example.com", "c@example.com"], MailLimits.Split(" a@example.com, b@example.com;;c@example.com "));
        Assert.Empty(MailLimits.Split("  "));
        Assert.True(MailLimits.Fits(50, 20, MailLimits.MaxBytes));
        Assert.False(MailLimits.Fits(51, 0, 0));
        Assert.False(MailLimits.Fits(1, 21, 0));
        Assert.False(MailLimits.Fits(1, 0, MailLimits.MaxBytes + 1));
    }
}
