using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Purchasing;
using MatBiz.Kernel.Companies;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Documents;
using MatBiz.Web.Files;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing;

/// <summary>What the checks of a paper of a supplier found, before its head.</summary>
public sealed record SupplierChecksCard
{
    /// <summary>The partial that draws it.</summary>
    public const string Partial = "/Areas/purchasing/Pages/Shared/_SupplierChecks.cshtml";

    /// <summary>What was found; what matters most first.</summary>
    public IReadOnlyList<SupplierCheckRow> Rows { get; init; } = [];

    /// <summary>The one who acts captured it and somebody else has to approve it.</summary>
    public bool Own { get; init; }

    /// <summary>Why a deviation was approved.</summary>
    public string? Reason { get; init; }

    /// <summary>Nothing speaks against it.</summary>
    public bool AllFits { get; init; }

    /// <summary>The report of a connected recogniser; null for none.</summary>
    public string? ReportHref { get; init; }
}

/// <summary>A row of the checks.</summary>
/// <param name="Code">The code of the check.</param>
/// <param name="Severity">How much it matters.</param>
/// <param name="Text">What was found.</param>
/// <param name="Href">Where it is looked at; null for nowhere.</param>
/// <param name="Label">What the link says.</param>
public sealed record SupplierCheckRow(string Code, InvoiceCheckSeverity Severity, string Text, string? Href, string? Label);

/// <summary>What is open to a supplier of an approved paper and what was booked on it, in the side.</summary>
public sealed record SupplierPaymentsCard(SupplierPaymentsDto Payments, DateOnly Today)
{
    /// <summary>The partial that draws it.</summary>
    public const string Partial = "/Areas/purchasing/Pages/Shared/_SupplierPayments.cshtml";
}

/// <summary>
/// The view of an invoice or a credit note of a supplier (W-04): what the checks found above the head, how each line fits its order, what is open and was paid
/// in the side, and the file as it came in as a download. Nothing is approved here that the checks stop.
/// </summary>
public abstract class SupplierPaperViewPage(IServiceProvider services, IncomingInvoiceService invoices, InvoiceMatchService matches, PayablesService payables) : DocumentViewPage(services)
{
    private InvoiceChecksDto? _checks;

    private SupplierPaymentsDto? _payments;

    protected override string Icon => TypeId == PurchasingDocuments.CreditNote ? PurchasingModule.CreditNoteIcon : PurchasingModule.InvoiceIcon;

    /// <summary>The file as it came in (<c>?handler=Original</c>), always as a download.</summary>
    public async Task<IActionResult> OnGetOriginalAsync(CancellationToken ct) => FileOf(await invoices.OriginalAsync(Id, ct));

    /// <summary>The report of the recogniser that read it (<c>?handler=Report</c>).</summary>
    public async Task<IActionResult> OnGetReportAsync(CancellationToken ct) => FileOf(await invoices.ReportAsync(Id, ct));

    protected override string? OriginalHref(DocumentDto document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return SupplierInvoiceView.TextOf(document, PurchasingDocuments.OriginalFileId) is null ? null : SupplierInvoiceView.Href(document.TypeId, document.Id) + "&handler=Original";
    }

    protected override Task<IReadOnlyDictionary<string, IReadOnlyList<Choice>>> FieldChoicesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<Choice>>>(new Dictionary<string, IReadOnlyList<Choice>>
        {
            [PurchasingDocuments.SourceFormat] =
            [
                .. new[] { InvoiceSources.Xml, InvoiceSources.PdfXml, InvoiceSources.Pdf, InvoiceSources.Recognized, InvoiceSources.File }
                    .Select(s => new Choice(s, T("purchasing.Source." + s))),
            ],
        });

    /// <summary>"Freigeben" only while nothing stops it, and with a field for the reason only when one is needed.</summary>
    protected override async Task<IReadOnlyList<DocumentActionDto>> StateActionsAsync(DocumentDto document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        _checks = await invoices.ChecksAsync(document.Id, ct);
        _payments = await payables.GetAsync(document.Id, ct);
        return
        [
            .. document.Actions
                .Where(a => a.Action != PurchaseInvoiceActions.Approve || _checks?.CanApprove == true)
                .Select(a => a.Action == PurchaseInvoiceActions.Approve ? a with { RequiresReason = _checks!.NeedsReason, OffersReason = false } : a),
        ];
    }

    protected override async Task<DocumentPanel?> LeadAsync(DocumentDto document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (_checks is not { } checks || (document.Phase != DocumentPhase.Draft && checks is { Checks.Count: 0, Reason: null, ReportFileId: null }))
        {
            return null;
        }

        var items = document.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.Id).ToList();
        var rows = new List<SupplierCheckRow>();
        foreach (var check in checks.Checks.OrderByDescending(c => c.Severity))
        {
            var at = check.LineId is { } line ? items.IndexOf(line) : -1;
            var text = at < 0 ? check.Text : T("doc.View.Problem.Line", at + 1, check.Text);
            var other = check.InvoiceId is { } id ? await Documents.GetAsync(id, ct) : null;
            rows.Add(new SupplierCheckRow(check.Code, check.Severity, text, other is null ? null : SupplierInvoiceView.Href(other.TypeId, other.Id), other is null ? null : T("purchasing.Checks.Open")));
        }

        return new DocumentPanel(SupplierChecksCard.Partial, new SupplierChecksCard
        {
            Rows = rows,
            AllFits = document.Phase == DocumentPhase.Draft && rows.Count == 0,
            Own = document.Phase == DocumentPhase.Draft && Actor.Has(PurchasingRights.InvoicesApprove) && invoices.IsOwn(document),
            Reason = checks.Reason,
            ReportHref = checks.ReportFileId is null ? null : SupplierInvoiceView.Href(document.TypeId, document.Id) + "&handler=Report",
        });
    }

    /// <summary>How each line fits its order; nothing where neither the line nor the supplier has one.</summary>
    protected override async Task<IReadOnlyDictionary<Guid, DocumentLineMark>> LineMarksAsync(DocumentDto document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (await matches.GetAsync(document.Id, ct) is not { } match)
        {
            return new Dictionary<Guid, DocumentLineMark>();
        }

        return match.Lines.Where(l => l.OrderLineId is not null || l.IsDeviation || match.Candidates.Count > 0).ToDictionary(l => l.LineId, l => new DocumentLineMark(
            l.Text,
            l.IsDeviation ? DocumentTone.Warning : l.OrderLineId is null || l.Result != InvoiceMatchResult.Ok ? DocumentTone.Neutral : DocumentTone.Success,
            l.OrderNumber,
            match.CanChange && (match.Candidates.Count > 0 || l.OrderLineId is not null) ? SupplierInvoiceView.MatchHref(document.Id, l.LineId) : null,
            T(l.OrderLineId is null ? "purchasing.Match.Choose" : "purchasing.Match.Change")));
    }

    protected override async Task<DocumentPanel?> PanelAsync(DocumentDto document, CancellationToken ct) =>
        _payments is { } payments ? new DocumentPanel(SupplierPaymentsCard.Partial, new SupplierPaymentsCard(payments, await Service<ICompanyClock>().TodayAsync(ct))) : null;

    /// <summary>Paying is the next step of an approved invoice; what a supplier owes is offset or comes back.</summary>
    protected override async Task<IReadOnlyList<RecordActionDto>> OwnActionsAsync(DocumentDto document, CancellationToken ct)
    {
        if (_payments is not { CanPay: true } payments)
        {
            return [];
        }

        if (payments.Balance.Open > 0m)
        {
            return [new RecordActionDto("purchasing.pay", T("purchasing.Pay.Title"), "dollar", SupplierInvoiceView.PayHref(Id), Tone: RecordTone.Primary)];
        }

        var refund = new RecordActionDto("purchasing.refund", T("purchasing.Pay.Refund"), "dollar", SupplierInvoiceView.PayHref(Id));
        return (await payables.OffsetTargetsAsync(Id, ct)).Count == 0
            ? [refund with { Tone = RecordTone.Primary }]
            : [new RecordActionDto("purchasing.offset", T("purchasing.Offset.Title"), "link", SupplierInvoiceView.OffsetHref(Id), Tone: RecordTone.Primary), refund];
    }

    private IActionResult FileOf(FileContent? file)
    {
        if (file is null)
        {
            return NotFound();
        }

        FileDownload.Prepare(Response, file);
        return new FileStreamResult(file.Content, file.ContentType);
    }
}

/// <summary>The editor of an invoice or a credit note of a supplier: one that is captured by hand came in today.</summary>
public abstract class SupplierPaperEditPage(IServiceProvider services) : DocumentEditPage(services)
{
    /// <summary>Only a credit note is asked for the invoice it corrects; what a file said of an invoice stays.</summary>
    protected override Task<IReadOnlyDictionary<string, IReadOnlyList<Choice>>> FieldChoicesAsync(CancellationToken ct) => TypeId == PurchasingDocuments.CreditNote
        ? base.FieldChoicesAsync(ct)
        : Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<Choice>>>(new Dictionary<string, IReadOnlyList<Choice>> { [PurchasingDocuments.InvoiceReference] = [] });

    protected override async Task<DocumentDefaults> DefaultsAsync(CancellationToken ct) => DocumentDefaults.None with
    {
        Fields = new Dictionary<string, JsonElement>
        {
            [PurchasingDocuments.ReceivedDate] = JsonSerializer.SerializeToElement((await Service<ICompanyClock>().TodayAsync(ct)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        },
    };
}
