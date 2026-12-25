using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>What the company changes at a tax case (<c>/tax/Case?key=taxable</c>): whether it is offered, its note on documents, the fields of the return. Its rules are fixed.</summary>
[RequireRight(TaxModule.Manage)]
public sealed class CaseModel(TaxSettingsService settings, IBizHost host) : TaxPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public string? Key { get; set; }

    /// <summary>The revision of the change when the form was drawn; 0 for a case nobody had changed.</summary>
    [BindProperty]
    public long Revision { get; set; }

    [BindProperty]
    public bool Active { get; set; }

    [BindProperty]
    public string? NoteDe { get; set; }

    [BindProperty]
    public string? NoteEn { get; set; }

    /// <summary>The fields per rate, in the order of <see cref="TaxCaseDto.Fields"/>.</summary>
    [BindProperty]
    public List<FieldsRow> Rows { get; set; } = [];

    /// <summary>The case.</summary>
    public TaxCaseDto Case { get; private set; } = null!;

    private IReadOnlyList<(string Key, string Label, VatFieldSide Side, VatFieldContent Content)> _fields = [];

    /// <summary>A row of the fields.</summary>
    public sealed class FieldsRow
    {
        public string? Base { get; set; }

        public string? Tax { get; set; }

        public string? InputTax { get; set; }
    }

    /// <summary>Whether the company owes a tax with this case: a sale, or a purchase whose tax it works out itself.</summary>
    public bool Owes => Case.Direction == TaxDirection.Output || Case.Fields.Any(f => f.Base is not null || f.Tax is not null);

    /// <summary>The fields that take a base, a tax, an input tax.</summary>
    public IReadOnlyList<Choice> BaseFields => Choices(f => f is { Side: VatFieldSide.Output, Content: not VatFieldContent.Tax });

    /// <inheritdoc cref="BaseFields"/>
    public IReadOnlyList<Choice> TaxFields => Choices(f => f is { Side: VatFieldSide.Output, Content: not VatFieldContent.Base });

    /// <inheritdoc cref="BaseFields"/>
    public IReadOnlyList<Choice> InputFields => Choices(f => f.Side == VatFieldSide.Input);

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        (Active, NoteDe, NoteEn, Revision) = (Case.Active, Case.NoteDe, Case.NoteEn, Case.Revision ?? 0);
        Rows = [.. Case.Fields.Select(f => new FieldsRow { Base = f.Base, Tax = f.Tax, InputTax = f.InputTax })];
        return Page();
    });

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            if (!await LoadAsync(ct))
            {
                return NotFound();
            }

            // the rates of the rows are those of the case: nobody types them
            var fields = Case.CanChangeFields && Rows.Count == Case.Fields.Count
                ? Case.Fields.Select((f, i) => new TaxCaseFieldsDto(f.Percent, Rows[i].Base, Rows[i].Tax, Rows[i].InputTax)).ToList()
                : Case.OwnFields ? [.. Case.Fields] : null;
            await settings.SaveCaseAsync(Case.Key, new CaseSettingInput(Active, NoteDe, NoteEn, fields), Revision, ct);
            Flash(Text.T("tax.Flash.CaseSaved"));
            return Redirect(TaxView.CasesPage);
        },
        async () => await LoadAsync(ct) ? Page() : NotFound());

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if ((await settings.CasesAsync(ct)).FirstOrDefault(c => c.Key == Key) is not { } known)
        {
            return false;
        }

        (Case, _fields) = (known, await settings.FormFieldsAsync(ct));
        return true;
    }

    private List<Choice> Choices(Func<(string Key, string Label, VatFieldSide Side, VatFieldContent Content), bool> takes) =>
        [new Choice(string.Empty, "\u2013"), .. _fields.Where(takes).Select(f => new Choice(f.Key, f.Label))];
}
