using System.Text.Json;
using MatBiz.Contracts.Fields;
using MatBiz.Kernel.Fields;

namespace MatBiz.Tests.Fields;

/// <summary>The checks of custom values without a database (<see cref="CustomFieldRules"/>), and the keys made from labels.</summary>
public sealed class CustomFieldRulesTests
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<LookupValueDto>> Lists = new Dictionary<string, IReadOnlyList<LookupValueDto>>
    {
        ["t.industry"] =
        [
            new("logistik", "Logistik", true, null, 10),
            new("handel", "Handel", true, null, 20),
            new("bergbau", "Bergbau", false, null, 30),
        ],
    };

    [Fact]
    public void Keys_come_from_labels()
    {
        Assert.Equal("gross-und-aussenhandel", LookupService.KeyOf("Gro\u00df- und Au\u00dfenhandel"));
        Assert.Matches(LookupService.KeyPattern(), LookupService.KeyOf("IT & Software"));
        Assert.Equal("it-software", LookupService.KeyOf("  IT & Software  "));
        Assert.Equal("value", LookupService.KeyOf("!!!"));
        Assert.Equal(60, LookupService.KeyOf(new string('a', 80)).Length);
    }

    [Theory]
    [InlineData(CustomFieldType.Text, "Hamburg", "\"Hamburg\"")]
    [InlineData(CustomFieldType.LongText, "Zeile 1\nZeile 2", "\"Zeile 1\\nZeile 2\"")]
    [InlineData(CustomFieldType.Number, "1.234,5", "1234.5")]
    [InlineData(CustomFieldType.Number, "120", "120")]
    [InlineData(CustomFieldType.Number, "-0.25", "-0.25")]
    [InlineData(CustomFieldType.Date, "2024-03-01", "\"2024-03-01\"")]
    [InlineData(CustomFieldType.Date, "1.3.2024", "\"2024-03-01\"")]
    [InlineData(CustomFieldType.Bool, "true", "true")]
    [InlineData(CustomFieldType.Bool, "false", "false")]
    [InlineData(CustomFieldType.Select, "handel", "\"handel\"")]
    [InlineData(CustomFieldType.MultiSelect, "handel,logistik", "[\"handel\",\"logistik\"]")]
    public void A_valid_value_of_each_type_is_stored_in_its_shape(CustomFieldType type, string text, string stored)
    {
        var result = Check([Field("f", type)], new() { ["f"] = [text] });

        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Values.Select(e => e.TextKey)));
        Assert.Equal(stored, JsonDocument.Parse(result.Json!).RootElement.GetProperty("f").GetRawText());
    }

    [Theory]
    [InlineData(CustomFieldType.Text, 501, "fields.Error.TooLong")]
    [InlineData(CustomFieldType.LongText, 4001, "fields.Error.TooLong")]
    public void A_text_that_is_too_long_is_refused(CustomFieldType type, int length, string error)
    {
        var result = Check([Field("f", type)], new() { ["f"] = [new string('x', length)] });

        Assert.Null(result.Json);
        Assert.Equal(error, result.Errors["f"].TextKey);
        Assert.Equal(["Feld f", (length - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)], result.Errors["f"].Args);
    }

    [Theory]
    [InlineData(CustomFieldType.Number, "viele", "fields.Error.Number")]
    [InlineData(CustomFieldType.Number, "1,2,3", "fields.Error.Number")]
    [InlineData(CustomFieldType.Date, "31.02.2024", "fields.Error.Date")]
    [InlineData(CustomFieldType.Date, "morgen", "fields.Error.Date")]
    [InlineData(CustomFieldType.Select, "raumfahrt", "fields.Error.NotInList")]
    [InlineData(CustomFieldType.MultiSelect, "handel,raumfahrt", "fields.Error.NotInList")]
    [InlineData(CustomFieldType.Reference, "42", "fields.Error.Reference")]
    public void An_invalid_value_of_each_type_is_refused(CustomFieldType type, string text, string error)
    {
        var result = Check([Field("f", type)], new() { ["f"] = [text] });

        Assert.False(result.Succeeded);
        Assert.Null(result.Json);
        Assert.Equal(error, result.Errors["f"].TextKey);
    }

    [Fact]
    public void A_yes_no_field_takes_the_first_posted_value_of_a_switch()
    {
        // a switch posts "true" and its hidden "false" when on, only "false" when off
        Assert.Equal("true", Stored(Check([Field("f", CustomFieldType.Bool)], new() { ["f"] = ["true", "false"] }), "f"));
        Assert.Equal("false", Stored(Check([Field("f", CustomFieldType.Bool)], new() { ["f"] = ["false"] }), "f"));
    }

    [Fact]
    public void A_field_that_is_not_sent_keeps_its_value()
    {
        const string before = """{"since":"2024-03-01","industry":"handel","old":"from a field that is gone"}""";
        var fields = new[] { Field("since", CustomFieldType.Date), Field("industry", CustomFieldType.Select), Field("employees", CustomFieldType.Number) };

        var result = Check(fields, new() { ["employees"] = ["130"] }, before);

        Assert.True(result.Succeeded);
        var json = JsonDocument.Parse(result.Json!).RootElement;
        Assert.Equal("2024-03-01", json.GetProperty("since").GetString());
        Assert.Equal("handel", json.GetProperty("industry").GetString());
        Assert.Equal(130m, json.GetProperty("employees").GetDecimal());
        Assert.Equal("from a field that is gone", json.GetProperty("old").GetString());

        // an empty value clears the field; nothing left is no JSON at all
        var cleared = Check([Field("since", CustomFieldType.Date)], new() { ["since"] = [""] }, """{"since":"2024-03-01"}""");
        Assert.True(cleared.Succeeded);
        Assert.Null(cleared.Json);
    }

    [Fact]
    public void A_new_required_field_must_be_filled()
    {
        var fields = new[] { Field("contract", CustomFieldType.Text) with { Required = true }, Field("note", CustomFieldType.Text) };

        // not sent at all (a record from before the field existed, changed through the API)
        var missing = Check(fields, new() { ["note"] = ["x"] }, """{"note":"y"}""");
        Assert.Equal("fields.Error.Required", missing.Errors["contract"].TextKey);
        Assert.Equal(["Feld contract"], missing.Errors["contract"].Args);

        // sent empty
        Assert.Equal("fields.Error.Required", Check(fields, new() { ["contract"] = ["  "] }).Errors["contract"].TextKey);

        // filled once, it may stay unsent afterwards
        Assert.True(Check(fields, new() { ["note"] = ["x"] }, """{"contract":"RV-1"}""").Succeeded);

        // a field that is switched off asks for nothing
        Assert.True(Check([fields[0] with { Active = false }], new Dictionary<string, string[]>()).Succeeded);
    }

    [Fact]
    public void A_choice_outside_the_list_is_refused()
    {
        var field = Field("industry", CustomFieldType.Select);

        var unknown = Check([field], new() { ["industry"] = ["raumfahrt"] });
        Assert.Equal("fields.Error.NotInList", unknown.Errors["industry"].TextKey);
        Assert.Equal(["raumfahrt", "Feld industry"], unknown.Errors["industry"].Args);

        // a value that is switched off is no new choice, but a record that has it keeps it
        Assert.Equal("fields.Error.NotInList", Check([field], new() { ["industry"] = ["bergbau"] }).Errors["industry"].TextKey);
        Assert.True(Check([field], new() { ["industry"] = ["bergbau"] }, """{"industry":"bergbau"}""").Succeeded);

        // a field without a list knows no value
        Assert.False(Check([field with { LookupKey = null }], new() { ["industry"] = ["handel"] }).Succeeded);
    }

    [Fact]
    public void A_reference_is_stored_with_its_app_id_and_label()
    {
        var id = Guid.CreateVersion7();
        var field = Field("partner", CustomFieldType.Reference);

        var result = Check([field], new() { ["partner"] = [id.ToString("N")], ["partner.label"] = ["Hafenkontor Partner GmbH"] });
        var stored = JsonDocument.Parse(result.Json!).RootElement.GetProperty("partner");
        Assert.Equal(id, stored.GetProperty("id").GetGuid());
        Assert.Equal(id.ToString("D"), stored.GetProperty("id").GetString());
        Assert.Equal("Hafenkontor Partner GmbH", stored.GetProperty("label").GetString());

        // the same record again without a label (a form) keeps the label; the label is cut at 200 characters
        var again = Check([field], new() { ["partner"] = [id.ToString()] }, result.Json);
        Assert.Equal("Hafenkontor Partner GmbH", JsonDocument.Parse(again.Json!).RootElement.GetProperty("partner").GetProperty("label").GetString());
        var longLabel = Check([field], new() { ["partner"] = [id.ToString()], ["partner.label"] = [new string('L', 300)] });
        Assert.Equal(200, JsonDocument.Parse(longLabel.Json!).RootElement.GetProperty("partner").GetProperty("label").GetString()!.Length);

        // no id is no reference
        Assert.Equal("fields.Error.Reference", Check([field], new() { ["partner"] = [Guid.Empty.ToString()] }).Errors["partner"].TextKey);
    }

    [Fact]
    public void The_api_shape_is_read_as_the_form_shape()
    {
        var id = Guid.CreateVersion7();
        var json = JsonDocument.Parse($$"""{"industry":"it","tags":["a","b"],"employees":120,"newsletter":true,"partner":{"id":"{{id}}","label":"P"},"gone":null}""").RootElement;

        var read = CustomFieldJson.Read(json);

        Assert.Equal(["it"], read["industry"]);
        Assert.Equal(["a", "b"], read["tags"]);
        Assert.Equal(["120"], read["employees"]);
        Assert.Equal(["true"], read["newsletter"]);
        Assert.Equal([id.ToString()], read["partner"]);
        Assert.Equal(["P"], read["partner.label"]);
        Assert.Empty(read["gone"]);
        Assert.Empty(CustomFieldJson.Read(null));
        Assert.Null(CustomFieldJson.Element(null));
        Assert.Null(CustomFieldJson.Element("[1]"));
        Assert.Equal(120, CustomFieldJson.Element("""{"employees":120}""")!.Value.GetProperty("employees").GetInt32());
    }

    private static CustomFieldDto Field(string key, CustomFieldType type) =>
        new(Guid.CreateVersion7(), "t.thing", key, "Feld " + key, type, null, 10, false,
            type is CustomFieldType.Select or CustomFieldType.MultiSelect ? "t.industry" : null,
            type == CustomFieldType.Reference ? "t.thing" : null, null, true, 1);

    private static CustomFieldResult Check(IReadOnlyList<CustomFieldDto> fields, Dictionary<string, string[]> input, string? before = null) =>
        CustomFieldRules.Validate(fields, input, before, Lists);

    private static string Stored(CustomFieldResult result, string key) => JsonDocument.Parse(result.Json!).RootElement.GetProperty(key).GetRawText();
}
