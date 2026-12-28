using System.Globalization;
using MatBiz.Domain.Site;

namespace MatBiz.Domain.Tests.Site;

/// <summary>The formula of a measurement (E-07): what it comes to, and what it refuses.</summary>
public sealed class MeasureExpressionTests
{
    [Theory]
    [InlineData("3 \u00d7 4,20 \u00d7 2,50", "31.5")]
    [InlineData("3*4.2*2.5", "31.5")]
    [InlineData("3x4,2X2,5", "31.5")]
    [InlineData("(3 + 1,5) \u00d7 2 - 1", "8")]
    [InlineData("2 + 3 \u00d7 4", "14")]
    [InlineData("10 - 2 - 3", "5")]
    [InlineData("12 / 4 / 3", "1")]
    [InlineData("12 : 5", "2.4")]
    [InlineData("10 \u00f7 3", "3.333")]
    [InlineData("0,0005", "0.001")]
    [InlineData("-0,0005", "-0.001")]
    [InlineData("-(2 \u00d7 1,25)", "-2.5")]
    [InlineData("3 \u2212 5", "-2")]
    [InlineData("2 \u00d7 -3", "-6")]
    [InlineData("1,250", "1.25")]
    [InlineData("7", "7")]
    [InlineData("0", "0")]
    public void A_formula_has_its_quantity(string formula, string expected) =>
        Assert.Equal(new MeasureResult(decimal.Parse(expected, CultureInfo.InvariantCulture), null), MeasureExpression.Evaluate(formula));

    [Theory]
    [InlineData(null, MeasureProblem.Empty)]
    [InlineData("  ", MeasureProblem.Empty)]
    [InlineData("5 / 0", MeasureProblem.DivisionByZero)]
    [InlineData("5 / (2 - 2)", MeasureProblem.DivisionByZero)]
    [InlineData("3 m \u00d7 2", MeasureProblem.Character)]
    [InlineData("2^3", MeasureProblem.Character)]
    [InlineData("System.Exit()", MeasureProblem.Character)]
    [InlineData("1.234,5", MeasureProblem.Number)]
    [InlineData("1.250", MeasureProblem.Number)]
    [InlineData("1,2,3", MeasureProblem.Number)]
    [InlineData("3,", MeasureProblem.Number)]
    [InlineData(",5", MeasureProblem.Number)]
    [InlineData("1 000", MeasureProblem.Syntax)]
    [InlineData("3 \u00d7", MeasureProblem.Syntax)]
    [InlineData("\u00d7 3", MeasureProblem.Syntax)]
    [InlineData("(3 + 2", MeasureProblem.Syntax)]
    [InlineData("3 + 2)", MeasureProblem.Syntax)]
    [InlineData("()", MeasureProblem.Syntax)]
    [InlineData("2 (3)", MeasureProblem.Syntax)]
    [InlineData("9999999 \u00d7 2", MeasureProblem.TooLarge)]
    [InlineData("99999999999999999999999999999999", MeasureProblem.TooLarge)]
    public void What_is_no_formula_says_why(string? formula, MeasureProblem problem) => Assert.Equal(new MeasureResult(null, problem), MeasureExpression.Evaluate(formula));

    [Theory]
    [InlineData("1,250", null)]
    [InlineData("2 \u00d7 1,250", null)]
    [InlineData("1.250", null)]
    [InlineData("1,25", "1.25")]
    [InlineData("1,2505", "1.251")]
    [InlineData("3 \u00d7 4.20", "12.6")]
    public void Who_writes_thousands_with_a_comma_is_asked_for_a_clear_number(string formula, string? expected)
    {
        var result = MeasureExpression.Evaluate(formula, commaGroups: true);
        Assert.Equal(expected is null ? new MeasureResult(null, MeasureProblem.Number) : new MeasureResult(decimal.Parse(expected, CultureInfo.InvariantCulture), null), result);
    }

    [Fact]
    public void A_formula_has_a_longest_length_so_its_parentheses_never_go_too_deep()
    {
        Assert.Equal(MeasureProblem.Syntax, MeasureExpression.Evaluate(new string('(', MeasureExpression.MaxLength)).Problem);
        Assert.Equal(MeasureProblem.TooLong, MeasureExpression.Evaluate(new string('(', MeasureExpression.MaxLength + 1)).Problem);
    }
}
