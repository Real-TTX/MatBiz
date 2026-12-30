using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Rendering.EInvoicing;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>
/// A step of every issue (V-08), before the PDF: a document of a type that <see cref="DocumentTypeDefinition.SupportsEInvoice"/> with
/// <see cref="EInvoiceFormat.Zugferd"/> or <see cref="EInvoiceFormat.XRechnung"/> is checked with <see cref="EInvoiceRules"/> (a finding stops the
/// issue: no number, nothing stored) and its XML stored as <c>kernel.DocumentArtifact</c> (<see cref="DocumentArtifactKind.Xml"/>, profile
/// <c>zugferd-en16931</c> or <c>xrechnung</c>) in the transaction of the issue. The <see cref="PdfIssueStep"/> then puts a ZUGFeRD XML into the PDF.
/// </summary>
internal sealed class EInvoiceIssueStep(IBizHost host, KernelDbContext db, EInvoiceDataBuilder builder) : IDocumentIssueStep
{
    public async Task OnIssuingAsync(DocumentIssueContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var document = context.Document;
        if (!context.Type.SupportsEInvoice || EInvoiceFormats.ProfileOf(document.EInvoiceFormat) is not { } profileName)
        {
            return;
        }

        var profile = ProfileOf(document.EInvoiceFormat);
        var data = await builder.BuildAsync(document, context.Type, ct);
        var findings = EInvoiceRules.Check(data, profile);
        if (findings.Count > 0)
        {
            throw new EInvoiceIncompleteException(findings, host.Actor.Language);
        }

        var xml = EInvoiceWriter.Xml(data, profile);
        var title = Text.In(BizLanguages.Normalize(document.Language), context.Type.TitleKeyOf(document.Kind));
        db.Add(new DocumentArtifact
        {
            DocumentAppId = document.Id,
            Kind = DocumentArtifactKind.Xml,
            Profile = profileName,
            FileName = DocumentFileNames.Of(title, document.Number, document.Language, ".xml"),
            ContentType = EInvoiceFormats.ContentType,
            Content = xml,
            Length = xml.LongLength,
            Sha256 = DocumentOutput.Hash(xml),
        });
    }

    /// <summary>The profile the package writes for <paramref name="format"/>.</summary>
    public static EInvoiceProfile ProfileOf(EInvoiceFormat format) =>
        format == EInvoiceFormat.XRechnung ? EInvoiceProfile.XRechnung : EInvoiceProfile.ZugferdEn16931;
}

/// <summary>
/// An issue refused because the e-invoice lacks something (V-08): code <c>einvoice_incomplete</c>, the codes of the findings in
/// <see cref="BizException.Field"/> (comma separated), every finding in <see cref="Findings"/> with its text in the language of the one who acts.
/// </summary>
public sealed class EInvoiceIncompleteException : BizException
{
    /// <summary>The code.</summary>
    public const string IncompleteCode = "einvoice_incomplete";

    /// <summary>The issue is refused because of <paramref name="findings"/>; their texts in <paramref name="language"/>.</summary>
    public EInvoiceIncompleteException(IReadOnlyList<EInvoiceFinding> findings, string? language)
        : base(IncompleteCode, "doc.Error.EInvoiceIncomplete", findings.Count, string.Join(" ", findings.Select(f => f.Text(language))))
    {
        Findings = [.. findings.Select(f => new DocumentProblemDto(f.Code, f.Field, null, true, f.Text(language)))];
        Field = string.Join(",", findings.Select(f => f.Code).Distinct(StringComparer.Ordinal));
    }

    /// <summary>What the e-invoice lacks: code, the value it is about (<c>Seller.Phone</c>), text.</summary>
    public IReadOnlyList<DocumentProblemDto> Findings { get; }
}
