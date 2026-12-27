using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;

namespace MatBiz.Site.Business;

/// <summary>
/// The share of labour at a line of an invoice for a private customer (<see cref="SiteNames.LabourExtension"/>): 0 to 100 percent of its amount, for the block "Im Rechnungsbetrag enthaltene
/// Lohnkosten". It is asked only at the invoices of a site whose customer is a private person, and nothing of it is printed at the line.
/// </summary>
internal sealed class LabourLines(IBizHost host, SiteBillingService billing) : ILineExtension
{
    public string Id => SiteNames.LabourExtension;

    public bool AppliesTo(LineScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return scope.DocumentType == InvoicingDocuments.Invoice;
    }

    public async Task<IReadOnlyList<LineFieldDto>> FieldsAsync(LineContext line, JsonElement? data, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(line);
        return await billing.AsksLabourAsync(line.DocumentId, ct)
            ?
            [
                new LineFieldDto(SiteNames.LabourPercent, Text.In(host.Actor.Language, "site.Field.Labour"), LineFieldType.Number, Percent(data)?.ToString("0.##", HomeClock.CultureOf(host.Actor.Language)), [])
                {
                    Hint = Text.In(host.Actor.Language, "site.Field.Labour.Hint"),
                },
            ]
            : [];
    }

    public Task<LineExtensionResult> ValidateAsync(LineContext line, JsonElement? data, LineStage stage, CancellationToken ct)
    {
        if (data is not { ValueKind: JsonValueKind.Object } given || !given.TryGetProperty(SiteNames.LabourPercent, out var value) || value.ValueKind == JsonValueKind.Null
            || (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString())))
        {
            return Task.FromResult(LineExtensionResult.Ok(null));
        }

        return Task.FromResult(Percent(data) is { } percent && SiteRules.IsProgress(percent)
            ? LineExtensionResult.Ok(Data(percent))
            : LineExtensionResult.Fail(SiteNames.LabourPercent, "site.Error.Percent"));
    }

    public Task<string?> PrintTextAsync(LineContext line, JsonElement? data, CancellationToken ct) => Task.FromResult<string?>(null);

    /// <summary>The data of a line with <paramref name="percent"/>.</summary>
    public static JsonElement Data(decimal percent) => JsonSerializer.SerializeToElement(new Dictionary<string, decimal>(StringComparer.Ordinal) { [SiteNames.LabourPercent] = percent });

    /// <summary>The share in the data of a line; null for none. A form sends it as a text.</summary>
    private static decimal? Percent(JsonElement? data)
    {
        if (data is not { ValueKind: JsonValueKind.Object } given || !given.TryGetProperty(SiteNames.LabourPercent, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(value.GetString()!.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) => number,
            _ => null,
        };
    }

    /// <summary>The labour in <paramref name="document"/> per rate; null while the share of a line is not known.</summary>
    public static IReadOnlyList<TaxShare>? Of(DocumentDto document) => ProgressBilling.Labour(
        [
            .. document.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => new LabourLine(
                l.TaxCase ?? document.TaxCase ?? string.Empty,
                l.TaxPercent,
                l.Amount,
                Percent(l.Extensions.TryGetValue(SiteNames.LabourExtension, out var data) ? data : null))),
        ],
        SiteInvoices.SharesOf(document));
}

/// <summary>What an invoice of a site must have: a statement that is right, and a warning for what is easily forgotten.</summary>
internal sealed class SiteInvoiceValidator(SiteBillingService billing) : IDocumentValidator
{
    public async Task ValidateAsync(DocumentValidationContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Type.Id != InvoicingDocuments.Invoice || context.Document.Kind != DocumentKind.Regular)
        {
            return;
        }

        var problems = await billing.ProblemsAsync(context.Document, ct);
        if (problems.Unknown is { } number)
        {
            context.Add("site_untied", "site.Problem.Untied", nameof(DocumentInput.Subject), blocking: false, args: number);
        }

        if (problems.Labour)
        {
            context.Add("site_labour_missing", "site.Problem.Labour", nameof(DocumentInput.Lines), blocking: false);
        }

        if (problems.Missing > 0)
        {
            context.Add("site_lines_missing", problems.Missing == 1 ? "site.Problem.Missing.One" : "site.Problem.Missing", nameof(DocumentInput.Lines), blocking: false, args: problems.Missing);
        }

        if (problems.Stale)
        {
            context.Add("site_statement_stale", "site.Problem.Stale", nameof(DocumentInput.ClosingText));
        }
    }
}

/// <summary>"Baustelle anlegen" at a confirmed order that is on no site, or the way to its site.</summary>
internal sealed class OrderSiteAction(IBizHost host, SiteService sites, IDocuments documents) : IRecordActions
{
    public string RecordType => SalesDocuments.Order;

    public async Task<IReadOnlyList<RecordActionDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var (actor, language) = (host.Actor, host.Actor.Language);
        if (!actor.Has(SiteModule.Read))
        {
            return [];
        }

        if (await sites.OfOrderAsync(record.Id, ct) is { } site)
        {
            return [new RecordActionDto("site.open", Text.In(language, "site.Action.Open"), SiteModule.SiteIcon, SiteModule.SitePages + "/Details?id=" + site.ToString("D"))];
        }

        return actor.Has(SiteModule.Write) && actor.Has(SiteModule.ReadOrders) && await documents.GetAsync(record.Id, ct) is { Phase: DocumentPhase.Issued }
            ? [new RecordActionDto("site.create", Text.In(language, "site.Action.Create"), SiteModule.SiteIcon, SiteModule.SitePages + "/Edit?orderId=" + record.Id.ToString("D"))]
            : [];
    }
}

/// <summary>"Zur Baustelle" at an invoice that was made for one.</summary>
internal sealed class InvoiceSiteAction(IBizHost host, SiteBillingService billing) : IRecordActions
{
    public string RecordType => InvoicingDocuments.Invoice;

    public async Task<IReadOnlyList<RecordActionDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return host.Actor.Has(SiteModule.Read) && host.Actor.Has(SiteModule.ReadInvoices) && await billing.OfInvoiceAsync(record.Id, ct) is { } site
            ? [new RecordActionDto("site.open", Text.In(host.Actor.Language, "site.Action.Open"), SiteModule.SiteIcon, SiteModule.SitePages + "/Details?tab=invoices&id=" + site.ToString("D"))]
            : [];
    }
}
