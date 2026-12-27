using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Documents.Archive;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>Something the check found, as it is stored: no sentence, so everybody reads it in their language.</summary>
internal sealed record IntegrityItem
{
    /// <summary>The number of the document, or the missing numbers.</summary>
    public string? Number { get; init; }

    public string? TypeId { get; init; }

    public Guid? DocumentId { get; init; }

    /// <summary>What is wrong with it (<c>tax.Integrity.Detail.*</c>); null where the point says it all.</summary>
    public string? Detail { get; init; }

    /// <summary>The day and the partner of a draft, which has no number.</summary>
    public DateOnly? Day { get; init; }

    public string? Partner { get; init; }
}

/// <summary>A point of the check, as it is stored.</summary>
internal sealed record IntegrityFinding(string Code, int Count, IReadOnlyList<IntegrityItem> Items);

/// <summary>
/// One walk through the documents of a period (S-03): it gathers the findings of the check, the sums and, for a month that is closed, the digest. The documents pass by one after the other, only counts and the
/// first findings stay.
/// </summary>
internal sealed class PeriodPass(TaxScope scope)
{
    /// <summary>How many things a point names.</summary>
    public const int MostItems = 20;

    /// <summary>The points a finding of which holds back the closing.</summary>
    public static bool Blocks(string code) => code != IntegrityCodes.Drafts;

    private readonly Dictionary<string, (int Count, List<IntegrityItem> Items)> _found = new(StringComparer.Ordinal)
    {
        [IntegrityCodes.Numbers] = (0, []), [IntegrityCodes.Hashes] = (0, []), [IntegrityCodes.Papers] = (0, []), [IntegrityCodes.Cases] = (0, []), [IntegrityCodes.Drafts] = (0, []),
    };

    public int Documents { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public decimal Net { get; private set; }

    public decimal Tax { get; private set; }

    public decimal Gross { get; private set; }

    /// <summary>Bills in another currency than the one of the company: in the count, not in the sums.</summary>
    public int OtherCurrency { get; private set; }

    /// <summary>The points in the order of the page.</summary>
    public IReadOnlyList<IntegrityFinding> Findings =>
        [.. new[] { IntegrityCodes.Numbers, IntegrityCodes.Hashes, IntegrityCodes.Papers, IntegrityCodes.Cases, IntegrityCodes.Drafts }.Select(c => new IntegrityFinding(c, _found[c].Count, _found[c].Items))];

    /// <summary>Whether nothing holds back the closing.</summary>
    public bool Passed => _found.All(f => f.Value.Count == 0 || !Blocks(f.Key));

    /// <summary>The whole check of a period.</summary>
    public async Task CheckAsync(DateOnly from, DateOnly to, PeriodDigest? digest, CancellationToken ct)
    {
        // read as MatBiz itself: a document counts whoever may see it, and also when its module was switched off since
        using (scope.Host.RunAs(BizActor.System(scope.RequireCompany())))
        {
            await StartAsync(ct);
            var archive = scope.Services.GetRequiredService<IDocumentArchive>();
            foreach (var number in await archive.NumbersAsync(from, to, ct))
            {
                Add(IntegrityCodes.Numbers, new IntegrityItem
                {
                    Number = number.First == number.Last ? number.First : number.First + " \u2013 " + number.Last, TypeId = number.TypeId, DocumentId = number.DocumentId,
                    Detail = number.Flaw == NumberFlaw.Order ? "order" : "gap",
                });
            }

            await foreach (var document in archive.IssuedAsync(from, to, ArchiveParts.Papers, ct))
            {
                Take(document, digest);
                await JudgeAsync(document, ct);
            }

            var drafts = await archive.DraftsAsync(from, to, MostItems, ct);
            _found[IntegrityCodes.Drafts] = (drafts.Count, [.. drafts.Drafts.Select(d => new IntegrityItem { TypeId = d.TypeId, DocumentId = d.Id, Day = d.Day, Partner = d.ContactName })]);
        }
    }

    /// <summary>Count, sums and digest alone, for holding a closed month against what stands there now.</summary>
    public async Task DigestAsync(DateOnly from, DateOnly to, PeriodDigest digest, CancellationToken ct)
    {
        using (scope.Host.RunAs(BizActor.System(scope.RequireCompany())))
        {
            await StartAsync(ct);
            await foreach (var document in scope.Services.GetRequiredService<IDocumentArchive>().IssuedAsync(from, to, ArchiveParts.None, ct))
            {
                Take(document, digest);
            }
        }
    }

    /// <summary>The same for the export, which walks through the documents itself.</summary>
    public async Task StartAsync(CancellationToken ct) => Currency = (await scope.CompanyAsync(ct)).Currency;

    private void Take(ArchivedDocument document, PeriodDigest? digest)
    {
        Documents++;
        digest?.Add(document.Id, document.ComputedHash);
        if (!document.Bills)
        {
            return;
        }

        if (document.Currency != Currency)
        {
            OtherCurrency++;
            return;
        }

        Net += document.Net;
        Tax += document.Tax;
        Gross += document.Gross;
    }

    private async Task JudgeAsync(ArchivedDocument document, CancellationToken ct)
    {
        IntegrityItem Item(string? detail = null) => new() { Number = document.Number ?? document.PartnerNumber, TypeId = document.TypeId, DocumentId = document.Id, Detail = detail };
        if (!document.IsIntact)
        {
            Add(IntegrityCodes.Hashes, Item());
        }

        if (document.ShowPrices && document.Lines.Any(l => l.Kind == DocumentLineKind.Item && l.TaxCase is null))
        {
            Add(IntegrityCodes.Cases, Item());
        }

        if (await PaperFlawAsync(document, ct) is { } flaw)
        {
            Add(IntegrityCodes.Papers, Item(flaw));
        }
    }

    /// <summary>What is wrong with the papers of a document; null for nothing. The paper of a partner is the file it came as; one that was typed in has none, and nobody can miss it here.</summary>
    private async Task<string?> PaperFlawAsync(ArchivedDocument document, CancellationToken ct)
    {
        if (document.Papers.Any(p => !p.IsIntact))
        {
            return "changed";
        }

        if (!document.IsReceived)
        {
            return document.Papers.All(p => p.Kind != DocumentArtifactKind.Pdf) ? "no_pdf"
                : document.EInvoice != EInvoiceFormat.None && document.Papers.All(p => p.Kind != DocumentArtifactKind.Xml) ? "no_xml"
                : null;
        }

        var (id, hash) = OriginalOf(document);
        if (id == Guid.Empty)
        {
            return null;
        }

        var files = scope.Services.GetRequiredService<IFiles>();
        return await files.FindAsync(id, ct) is not { } file || (await files.MissingAsync([id], ct)).Count > 0 ? "no_original"
            : hash is not null && !string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase) ? "changed"
            : null;
    }

    /// <summary>The file the paper of a partner came as and the hash noted with it; an empty id for none. A counter document has the one of its original.</summary>
    internal static (Guid Id, string? Hash) OriginalOf(ArchivedDocument document)
    {
        if (!document.IsReceived || document.Kind != DocumentKind.Regular || document.Fields is null)
        {
            return default;
        }

        using var fields = JsonDocument.Parse(document.Fields);
        string? Text(string key) => fields.RootElement.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        return Guid.TryParse(Text(PurchasingDocuments.OriginalFileId), out var id) ? (id, Text(PurchasingDocuments.OriginalHash)) : default;
    }

    private void Add(string code, IntegrityItem item)
    {
        var (count, items) = _found[code];
        if (items.Count < MostItems)
        {
            items.Add(item);
        }

        _found[code] = (count + 1, items);
    }
}
