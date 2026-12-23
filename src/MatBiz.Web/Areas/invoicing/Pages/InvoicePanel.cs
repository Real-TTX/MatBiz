using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Web.Documents;

namespace MatBiz.Web.Areas.Invoicing.Pages;

/// <summary>
/// The card "Zahlung" in the view of an invoice or a credit note: what was asked for, credited and paid, what is open (or overpaid), the e-invoice that
/// was checked at the issue, and since when nothing can be changed any more. A draft has none.
/// </summary>
public sealed record InvoicePanel
{
    /// <summary>The partial that draws it.</summary>
    public const string Partial = "/Areas/invoicing/Pages/_InvoicePanel.cshtml";

    /// <summary>The document.</summary>
    public required DocumentDto Document { get; init; }

    /// <summary>What is open of the invoice; null for a credit note.</summary>
    public InvoiceBalanceDto? Balance { get; init; }

    /// <summary>Something is open and its day is over.</summary>
    public bool IsOverdue { get; init; }

    /// <summary>The name of the dunning level while something is open; null for none.</summary>
    public string? Dunning { get; init; }

    /// <summary>The day it was issued, where the person is.</summary>
    public required DateOnly FixedOn { get; init; }

    /// <summary>What the stored e-invoice is ("ZUGFeRD · EN 16931"); null without one.</summary>
    public string? EInvoice { get; init; }

    /// <summary>The language of the person.</summary>
    public required string Language { get; init; }

    /// <summary>The panel of <paramref name="document"/>; null for a draft.</summary>
    public static async Task<DocumentPanel?> LoadAsync(IServiceProvider services, DocumentDto document, string language, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(document);
        if (document.IssuedAt is not { } issued)
        {
            return null;
        }

        var balance = document.TypeId == InvoicingDocuments.Invoice ? await services.GetRequiredService<InvoiceService>().BalanceAsync(document.Id, ct) : null;
        var xml = (await services.GetRequiredService<IDocumentOutput>().ArtifactsAsync(document.Id, ct)).FirstOrDefault(a => a.Kind == DocumentArtifactKind.Xml);
        return new DocumentPanel(Partial, new InvoicePanel
        {
            Document = document,
            Balance = balance,
            IsOverdue = document.Phase == DocumentPhase.Issued && balance?.IsOverdue(await services.GetRequiredService<ICompanyClock>().TodayAsync(ct)) == true,
            Dunning = balance is { DunningLevel: > 0, Open: > 0m }
                ? (await services.GetRequiredService<IReceivablesReader>().DunningNamesAsync(ct)).GetValueOrDefault(balance.DunningLevel)
                : null,
            FixedOn = DateOnly.FromDateTime(HomeClock.Local(issued, services.GetRequiredService<IBizHost>().Actor.TimeZone)),
            EInvoice = xml is null ? null : document.EInvoiceFormat == EInvoiceFormat.XRechnung ? "XRechnung" : "ZUGFeRD \u00b7 EN\u00a016931",
            Language = language,
        });
    }
}
