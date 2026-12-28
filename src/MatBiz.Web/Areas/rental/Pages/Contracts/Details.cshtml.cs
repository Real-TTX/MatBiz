using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages.Contracts;

/// <summary>A rental contract (<c>/rental/Contracts/Details?id=</c>): its units, the deposit, what is billed, and the next step.</summary>
[RequireRight(RentalModule.Read)]
public sealed class DetailsModel(RentalContractService contracts, RentalBillingService billing, AuditTrail audit, IRecordLinks links, IRecordContributions contributions, IBizHost host) : RentalPageModel(host)
{
    private const string ContractTab = "contract";

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The revision the person saw when it pressed a button.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>Whether the person said yes to giving up what is not billed.</summary>
    [BindProperty]
    public bool Waive { get; set; }

    public RentalContractDto Contract { get; private set; } = null!;

    public RecordTabsModel Tabs { get; private set; } = null!;

    public PageResult<AuditEntryDto> History { get; private set; } = null!;

    /// <summary>The page of the customer; null for whoever may not open it.</summary>
    public string? ContactHref { get; private set; }

    /// <summary>The address of the customer, line by line.</summary>
    public IEnumerable<string> Address => Contract.Address is { } a
        ? new[] { a.Addition, a.Street, string.Join(' ', new[] { a.PostalCode, a.City }.Where(p => !string.IsNullOrEmpty(p))) }.OfType<string>().Where(p => p.Length > 0)
        : [];

    /// <summary>The hour something has to be back.</summary>
    public int ReturnHour => contracts.ReturnHour;

    /// <summary>Whether something can be billed now, by the one who acts.</summary>
    public bool CanBill { get; private set; }

    /// <summary>Whether rent, or something kept of the deposit, stands on no invoice, or was taken out of its invoice.</summary>
    public bool IsUnbilled { get; private set; }

    /// <summary>Whether the one who acts may bill rent, and so open again what somebody took out of an invoice.</summary>
    public bool MayBill => billing.MayBill;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await contracts.FindAsync(Id, ct) is not { } contract)
        {
            return NotFound();
        }

        Contract = contract;
        IsUnbilled = contract.Unbilled > 0m || contract.HasMissing || contract.Deposits.Any(d => d is { InvoiceTaxCase: not null, IsBilled: false });
        if (billing.MayBill && RentalRules.IsBillable(contract.Status))
        {
            var due = await billing.PreviewAsync(Id, ct: ct);
            CanBill = due.Amount > 0m || due.Retained > 0m;
        }

        var record = new RecordRef(RentalNames.ContractRecord, Id);
        ContactHref = links.HrefOf(new RecordRef(RentalTabs.ContactType, contract.ContactId));
        History = await audit.HistoryAsync(record, ct: ct);
        Tabs = await RecordView.TabsAsync(contributions, record, [new RecordTabDto(ContractTab, Text.T("rental.Record.Contract"), RentalModule.ContractIcon, RentalView.Contract(Id), null)], ContractTab, ct);
        return Page();
    }

    public Task<IActionResult> OnPostReserveAsync(CancellationToken ct) =>
        DoAsync(() => contracts.ReserveAsync(Id, Revision, ct), Text.T("rental.Flash.Reserved"), RentalView.Contract(Id));

    public Task<IActionResult> OnPostReopenAsync(CancellationToken ct) =>
        DoAsync(() => billing.ReopenAsync(Id, Revision, ct), Text.T("rental.Flash.Reopened"), RentalView.Contract(Id));

    public Task<IActionResult> OnPostCloseAsync(CancellationToken ct) =>
        DoAsync(() => contracts.CloseAsync(Id, Revision, Waive, ct), Text.T("rental.Flash.Closed"), RentalView.Contract(Id));
}
