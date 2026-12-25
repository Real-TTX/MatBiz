using MatBiz.Contracts;
using MatBiz.Contracts.Assistant;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Assistant;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Dunning;

/// <summary>
/// One dunning level (<c>/payments/Dunning/Level?place=2</c>, without a place a further one after the last): its name, when it comes, what it costs, what the letter says. Only the last level can be
/// deleted, so the others keep their places.
/// </summary>
[RequireRight(PaymentsModule.Manage)]
public sealed class LevelModel(DunningService dunning, IBizHost host, ITextSuggester texts) : PaymentPageModel(host)
{
    /// <summary>The place of the level; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public int? Place { get; set; }

    /// <summary>The revision of the levels when the form was drawn.</summary>
    [BindProperty]
    public long Revision { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? DaysAfter { get; set; } = "14";

    [BindProperty]
    public string? PaymentDays { get; set; } = "7";

    [BindProperty]
    public string? Fee { get; set; }

    [BindProperty]
    public bool ChargeInterest { get; set; }

    [BindProperty]
    public string? MailTemplate { get; set; }

    [BindProperty]
    public string? LetterText { get; set; }

    /// <summary>The name the level had when the form was drawn.</summary>
    public string? Shown { get; private set; }

    /// <summary>Whether the level is the last one and not the only one.</summary>
    public bool MayDelete { get; private set; }

    /// <summary>The mail templates to choose from.</summary>
    public static IReadOnlyList<Choice> Templates => [.. DunningService.MailTemplates.Select((t, i) => new Choice(t, Text.T("payments.Template." + (i + 1))))];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            var stored = await dunning.LevelsAsync(ct);
            if (Place is null && stored.Levels.Count >= DunningService.MaxLevels)
            {
                return Redirect(PaymentsModule.LevelPages);
            }

            if (!Look(stored))
            {
                return NotFound();
            }

            Revision = stored.Revision;
            MailTemplate = DunningService.MailTemplates[^1];
            if (Place is { } place)
            {
                var level = stored.Levels[place - 1];
                (Name, DaysAfter, PaymentDays) = (level.Name, DocumentFormat.Whole(level.DaysAfter), DocumentFormat.Whole(level.PaymentDays));
                (Fee, ChargeInterest, MailTemplate, LetterText) = (DocumentFormat.Amount(level.Fee, Language, blankZero: true), level.ChargeInterest, level.MailTemplate, level.Text);
            }

            return Page();
        },
        () => Task.FromResult<IActionResult>(Page()));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => StoreAsync(
        levels =>
        {
            var fee = string.IsNullOrWhiteSpace(Fee) ? 0m : ReadAmount(Fee, nameof(Fee));
            var after = ReadDays(DaysAfter, nameof(DaysAfter));
            var pay = ReadDays(PaymentDays, nameof(PaymentDays));
            if (fee is null || after is null || pay is null)
            {
                return null;
            }

            var level = new DunningLevelDto(Place ?? levels.Count + 1, Name ?? string.Empty, after.Value, fee.Value, ChargeInterest, pay.Value, MailTemplate ?? string.Empty, LetterText);
            return Place is { } place ? [.. levels.Select(l => l.Level == place ? level : l)] : [.. levels, level];
        },
        "payments.Flash.LevelSaved",
        ct);

    /// <summary>"Text vorschlagen" at the text of the letter (C-06): the name of the level and what stands there is asked about; nothing is saved.</summary>
    public Task<IActionResult> OnPostSuggestAsync([FromQuery] string? act, [FromQuery] Guid? proposal, CancellationToken ct) => TextSuggestions.AnswerAsync(
        this, texts, nameof(LetterText), act, proposal,
        () => new TextSuggestionInput(ProposalKind.DunningText) { Subject = Name, Text = LetterText },
        text => LetterText = text,
        async () => Look(await dunning.LevelsAsync(ct)) ? Page() : NotFound(),
        ct);

    /// <summary>Takes the last level away.</summary>
    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => StoreAsync(levels => MayDelete ? [.. levels.SkipLast(1)] : levels, "payments.Flash.LevelDeleted", ct);

    private Task<IActionResult> StoreAsync(Func<IReadOnlyList<DunningLevelDto>, IReadOnlyList<DunningLevelDto>?> change, string flash, CancellationToken ct) => BookAsync(
        async () =>
        {
            var stored = await dunning.LevelsAsync(ct);
            if (!Look(stored))
            {
                return NotFound();
            }

            if (change(stored.Levels) is not { } levels)
            {
                return Page();
            }

            await dunning.SaveLevelsAsync(levels, Revision, ct);
            Flash(Text.T(flash));
            return Redirect(PaymentsModule.LevelPages);
        },
        async () => Look(await dunning.LevelsAsync(ct)) ? Page() : NotFound());

    private bool Look(DunningLevelsDto stored)
    {
        if (Place is { } place && (place < 1 || place > stored.Levels.Count))
        {
            return false;
        }

        Shown = Place is { } shown ? stored.Levels[shown - 1].Name : null;
        MayDelete = Place == stored.Levels.Count && stored.Levels.Count > 1;
        return true;
    }

    private int? ReadDays(string? text, string field)
    {
        if (DocumentFormat.TryRead(text, Language, out var days) && days is >= 0m and <= 365m && days == decimal.Truncate(days))
        {
            return (int)days;
        }

        AddError(field, Text.T("payments.Error.LevelDays"));
        return null;
    }
}
