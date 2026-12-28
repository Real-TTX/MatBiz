using MatBiz.Contracts.Pricelists;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages;

/// <summary>Limit and delivery block of a customer (<c>/pricelists/CreditEdit?id=</c>).</summary>
[RequireRight(PricelistRights.Credit)]
public sealed class CreditEditModel(CreditService credits, IBizHost host) : PricelistsPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Limit { get; set; }

    [BindProperty]
    public bool IsUnlimited { get; set; }

    [BindProperty]
    public bool IsBlocked { get; set; }

    [BindProperty]
    public string? BlockReason { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    public CreditStateDto Credit { get; private set; } = null!;

    /// <summary>What an empty limit means: the one of the settings, or none.</summary>
    public string LimitHint => credits.DefaultLimit is { } standard
        ? Text.T("pricelists.Field.Limit.Default", DocumentFormat.Money(standard, Credit.Currency, Language))
        : Text.T("pricelists.Field.Limit.None");

    /// <summary>Whether "without a limit" says anything: there is one for everybody, or it was chosen while there was.</summary>
    public bool CanBeUnlimited => credits.DefaultLimit is not null || IsUnlimited;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        (Revision, IsUnlimited, IsBlocked, BlockReason, Notes) = (Credit.Revision, Credit.IsUnlimited, Credit.IsBlocked, Credit.BlockReason, Credit.Notes);
        Limit = Credit.CreditLimit is { } limit ? DocumentFormat.Price(limit, Language) : null;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        var input = new CreditInput
        {
            CreditLimit = ReadNumber(Limit, nameof(Limit)), IsUnlimited = IsUnlimited, IsBlocked = IsBlocked, BlockReason = BlockReason, Notes = Notes, Revision = Revision,
        };
        if (await TryAsync(() => credits.SaveAsync(Id, input, ct)) is { } answer)
        {
            return answer;
        }

        Flash(Text.T("pricelists.Credit.Saved"));
        return Redirect(PricelistsView.Credit(Id));
    }

    protected override string FieldOf(string field) => field == nameof(CreditInput.CreditLimit) ? nameof(Limit) : field;

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        Credit = (await credits.FindAsync(Id, ct))!;
        return Credit is not null;
    }
}
