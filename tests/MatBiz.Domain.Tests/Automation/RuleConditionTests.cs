using System.Text.Json;
using MatBiz.Domain.Automation;

namespace MatBiz.Domain.Tests.Automation;

/// <summary>The conditions of a rule: every comparison with text and number, a missing field, several conditions.</summary>
public sealed class RuleConditionTests
{
    private static readonly RuleFields Fields = RuleFields.Of(
        "contacts.contact.created",
        JsonSerializer.SerializeToElement(new { name = "Nordwind GmbH", total = 1500.5m, count = 12, code = "42", isCustomer = true, empty = "" }),
        "de");

    [Theory]
    // text: without regard to case
    [InlineData("name", ConditionOperator.Equals, "nordwind gmbh", true)]
    [InlineData("name", ConditionOperator.Equals, "Nordwind", false)]
    [InlineData("name", ConditionOperator.NotEquals, "Werft Kranich", true)]
    [InlineData("name", ConditionOperator.NotEquals, "NORDWIND GMBH", false)]
    [InlineData("name", ConditionOperator.Contains, "WIND", true)]
    [InlineData("name", ConditionOperator.Contains, "Kranich", false)]
    [InlineData("name", ConditionOperator.GreaterThan, "Anker", true)]
    [InlineData("name", ConditionOperator.LessThan, "Anker", false)]
    [InlineData("name", ConditionOperator.IsEmpty, null, false)]
    [InlineData("name", ConditionOperator.IsNotEmpty, null, true)]
    // numbers as numbers, with a point or a comma
    [InlineData("total", ConditionOperator.Equals, "1500.5", true)]
    [InlineData("total", ConditionOperator.Equals, "1500,50", true)]
    [InlineData("total", ConditionOperator.NotEquals, "1500", true)]
    [InlineData("total", ConditionOperator.GreaterThan, "1000", true)]
    [InlineData("total", ConditionOperator.GreaterThan, "1500,5", false)]
    [InlineData("total", ConditionOperator.LessThan, "2000", true)]
    [InlineData("count", ConditionOperator.GreaterThan, "9", true)]
    [InlineData("count", ConditionOperator.LessThan, "9", false)]
    [InlineData("count", ConditionOperator.Contains, "2", true)]
    // a number in a text field is compared as a number
    [InlineData("code", ConditionOperator.GreaterThan, "9", true)]
    [InlineData("code", ConditionOperator.Equals, "42.0", true)]
    // yes/no
    [InlineData("isCustomer", ConditionOperator.Equals, "ja", true)]
    [InlineData("isCustomer", ConditionOperator.Equals, "true", true)]
    [InlineData("isCustomer", ConditionOperator.Equals, "nein", false)]
    [InlineData("isCustomer", ConditionOperator.NotEquals, "no", true)]
    [InlineData("isCustomer", ConditionOperator.GreaterThan, "0", false)]
    // an empty text
    [InlineData("empty", ConditionOperator.IsEmpty, null, true)]
    [InlineData("empty", ConditionOperator.IsNotEmpty, null, false)]
    [InlineData("empty", ConditionOperator.Equals, "", true)]
    // a missing field: only "not equal" and "empty" hold
    [InlineData("missing", ConditionOperator.Equals, "x", false)]
    [InlineData("missing", ConditionOperator.NotEquals, "x", true)]
    [InlineData("missing", ConditionOperator.Contains, "x", false)]
    [InlineData("missing", ConditionOperator.GreaterThan, "0", false)]
    [InlineData("missing", ConditionOperator.LessThan, "0", false)]
    [InlineData("missing", ConditionOperator.IsEmpty, null, true)]
    [InlineData("missing", ConditionOperator.IsNotEmpty, null, false)]
    // the type of the event is a field
    [InlineData("type", ConditionOperator.Equals, "contacts.contact.created", true)]
    public void A_condition_compares_a_field_with_its_value(string field, ConditionOperator op, string? value, bool expected) =>
        Assert.Equal(expected, new RuleCondition(field, op, value).Matches(Fields));

    [Fact]
    public void Every_condition_must_hold()
    {
        RuleCondition[] both = [new("name", ConditionOperator.Contains, "nord"), new("total", ConditionOperator.GreaterThan, "1000")];
        Assert.True(RuleCondition.All(both, Fields));
        Assert.False(RuleCondition.All([.. both, new RuleCondition("isCustomer", ConditionOperator.Equals, "nein")], Fields));
        Assert.True(RuleCondition.All([], Fields));
    }

    [Theory]
    // E-14-engine-5: points between thousands in German, never a comparison of a number as text
    [InlineData("de", 900, ConditionOperator.GreaterThan, "1.500", false)]
    [InlineData("de", 900, ConditionOperator.GreaterThan, "1.500,00", false)]
    [InlineData("de", 900, ConditionOperator.LessThan, "1.500,00", true)]
    [InlineData("de", 1500, ConditionOperator.Equals, "1.500,00", true)]
    [InlineData("de", 1500, ConditionOperator.Equals, "1.500", true)]
    [InlineData("de", 1500, ConditionOperator.Equals, "1,500", false)]
    [InlineData("de", 1200, ConditionOperator.GreaterThan, "1.500,00", false)]
    [InlineData("de", 1500, ConditionOperator.GreaterThan, "viel", false)]
    [InlineData("de", 1500, ConditionOperator.LessThan, "viel", false)]
    [InlineData("de", 1500, ConditionOperator.Equals, "viel", false)]
    [InlineData("de", 1500, ConditionOperator.NotEquals, "viel", true)]
    [InlineData("en", 1500, ConditionOperator.Equals, "1,500", true)]
    [InlineData("en", 1500, ConditionOperator.Equals, "1,500.00", true)]
    [InlineData("en", 900, ConditionOperator.GreaterThan, "1,500", false)]
    public void Numbers_are_read_in_the_language_of_the_company(string language, int total, ConditionOperator op, string value, bool expected)
    {
        var fields = RuleFields.Of("x.invoice.issued", JsonSerializer.SerializeToElement(new { total }), language);
        Assert.Equal(expected, new RuleCondition("total", op, value).Matches(fields));
    }

    [Theory]
    [InlineData("1.500", "de", 1500.0)]
    [InlineData("1.500,25", "de", 1500.25)]
    [InlineData("-12.345.678,9", "de", -12345678.9)]
    [InlineData("1.5", "de", 1.5)]
    [InlineData("1,500", "en", 1500.0)]
    [InlineData("1,500.25", "en", 1500.25)]
    [InlineData("1500,5", "en", 1500.5)]
    [InlineData("1.500.5", "de", null)]
    public void Numbers_with_separators_between_thousands(string text, string language, double? expected) =>
        Assert.Equal(expected is { } e ? (decimal)e : null, RuleCondition.ParseNumber(text, language));

    [Theory]
    [InlineData("1500.5", 1500.5)]
    [InlineData("1500,5", 1500.5)]
    [InlineData(" -3 ", -3.0)]
    [InlineData("1,500.25", null)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    public void Numbers_are_read_with_a_point_or_a_comma(string text, double? expected) =>
        Assert.Equal(expected is { } e ? (decimal)e : null, RuleCondition.ParseNumber(text));
}
