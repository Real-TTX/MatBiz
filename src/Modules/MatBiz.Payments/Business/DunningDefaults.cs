using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Texts;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Payments.Business;

/// <summary>The dunning levels a company starts with: a reminder and two dunning letters, without fees and interest. From then on they belong to the company.</summary>
internal static class DunningDefaults
{
    /// <summary>The mail templates the module brings, by level; a further level takes the last one.</summary>
    public static IReadOnlyList<string> Templates { get; } = ["payments.dunning.1", "payments.dunning.2", "payments.dunning.3"];

    /// <summary>The template of a letter over invoices of different levels: it claims of none that it was dunned before.</summary>
    public const string MixedTemplate = "payments.dunning.mixed";

    private static readonly int[] Days = [7, 14, 14];

    /// <summary>The template of <paramref name="level"/>.</summary>
    public static string TemplateOf(int level) => Templates[Math.Clamp(level, 1, Templates.Count) - 1];

    /// <summary>The name of a level on a letter in <paramref name="language"/>: one the company left as it came is translated, its own name stays.</summary>
    public static string NameIn(DunningLevel level, string language)
    {
        var key = "payments.Dunning.Level." + level.Level.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return level.Level <= Days.Length && BizLanguages.Codes.Any(l => Text.In(l, key) == level.Name) ? Text.In(language, key) : level.Name;
    }

    /// <summary>Creates the levels, in the language of the company, when it never had any.</summary>
    public static async Task EnsureAsync(PaymentScope scope, CancellationToken ct)
    {
        scope.RequireCompany();
        if (await scope.Db.DunningLevel.AnyAsync(ct))
        {
            return;
        }

        var language = (await scope.Service<ICompanyReader>().CurrentAsync(ct)).Language;
        for (var i = 0; i < Days.Length; i++)
        {
            var level = i + 1;
            scope.Db.Add(new DunningLevel
            {
                AppId = Guid.CreateVersion7(),
                Level = level,
                Name = Text.In(language, "payments.Dunning.Level." + level.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                DaysAfter = Days[i],
                PaymentDays = 7,
                MailTemplate = TemplateOf(level),
            });
        }

        await scope.Db.SaveChangesAsync(ct);
    }
}
