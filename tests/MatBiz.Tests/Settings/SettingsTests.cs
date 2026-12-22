using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Settings;

namespace MatBiz.Tests.Settings;

/// <summary>The checks of setting values (<see cref="SettingRules"/>), taken over from generation 2 (<c>SettingsTests</c>).</summary>
public sealed class SettingsTests
{
    private static readonly SettingDefinition[] Definitions =
    [
        new("prefix", "test.Prefix", SettingType.Text) { Max = 5, Pattern = "^[A-Z-]*$" },
        new("digits", "test.Digits", SettingType.Number) { Min = 3, Max = 10, Required = true },
        new("useLimit", "test.UseLimit", SettingType.Bool),
        new("limit", "test.Limit", SettingType.Number) { Required = true, ShowIf = "useLimit", Min = 0 },
        new("mode", "test.Mode", SettingType.Select) { Options = [new("a", "test.A"), new("b", "test.B")] },
        new("hook", "test.Hook", SettingType.Url),
    ];

    private static IReadOnlyDictionary<string, SettingErrorDto> Check(params (string Key, string? Value)[] values) =>
        SettingRules.Validate(Definitions, values.ToDictionary(v => v.Key, v => v.Value), companyLevel: false);

    [Fact]
    public void Valid_values_pass() =>
        Assert.Empty(Check(("prefix", "K-"), ("digits", "5"), ("useLimit", "true"), ("limit", "1000"), ("mode", "b"), ("hook", "https://x.test")));

    [Fact]
    public void Each_rule_of_a_definition_is_checked_on_the_server()
    {
        var errors = Check(("prefix", "toolong"), ("digits", "2"), ("mode", "c"), ("hook", "ftp://x"));
        Assert.Equal(["digits", "hook", "mode", "prefix"], errors.Keys.Order(StringComparer.Ordinal));

        // the errors are text keys with their values, never sentences
        Assert.Equal((SettingRules.Min, (object)3m), (errors["digits"].TextKey, errors["digits"].Args.Single()));
        Assert.Equal(SettingRules.NotUrl, errors["hook"].TextKey);
        Assert.Equal(SettingRules.NotOption, errors["mode"].TextKey);
        Assert.Equal((SettingRules.MaxLength, (object)5), (errors["prefix"].TextKey, errors["prefix"].Args.Single()));
    }

    [Fact]
    public void A_dependent_field_is_required_only_when_it_is_shown()
    {
        Assert.DoesNotContain("limit", Check(("digits", "5"), ("useLimit", "false")).Keys);
        Assert.Contains("limit", Check(("digits", "5"), ("useLimit", "true,false")).Keys);
    }

    [Fact]
    public void On_the_level_of_a_company_an_empty_value_means_the_global_one() =>
        Assert.Empty(SettingRules.Validate(Definitions, new Dictionary<string, string?> { ["digits"] = string.Empty }, companyLevel: true));

    [Theory]
    [InlineData("true,false", "true")]
    [InlineData("false", "false")]
    [InlineData("on", "true")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_switch_posts_true_or_false(string? posted, string? stored) =>
        Assert.Equal(stored, SettingRules.Normalize(Definitions[2], posted));

    [Fact]
    public void Every_error_and_group_has_a_text()
    {
        MatBiz.Kernel.Texts.TextCatalog.AddSource(typeof(MatBiz.Web.Hosting.MatBizWeb).Assembly);
        string[] keys =
        [
            SettingRules.Required, SettingRules.NotBool, SettingRules.NotOption, SettingRules.NotUrl, SettingRules.NotEmail, SettingRules.NotNumber,
            SettingRules.Min, SettingRules.Max, SettingRules.MinLength, SettingRules.MaxLength, SettingRules.Pattern, SettingRules.Unknown,
            .. Enum.GetValues<SettingsGroup>().Select(g => "settings.Group." + g),
        ];
        foreach (var key in keys)
        {
            Assert.NotNull(MatBiz.Kernel.Texts.TextCatalog.Find(key, "de"));
            Assert.NotNull(MatBiz.Kernel.Texts.TextCatalog.Find(key, "en"));
        }
    }
}
