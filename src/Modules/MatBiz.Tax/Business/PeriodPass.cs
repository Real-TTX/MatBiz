using System.Diagnostics;
using System.Security.Cryptography;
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
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;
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

    /// <summary>The first and the last missing number, or twice the number out of order.</summary>
    public string? First { get; init; }

    public string? Last { get; init; }

    /// <summary>Whether the content of the document is not what was issued: nothing about it can be confirmed.</summary>
    public bool IsChanged { get; init; }

    /// <summary>Why it is as it is, when somebody confirmed it before the run (<see cref="IntegrityConfirmation"/>).</summary>
    public string? Reason { get; init; }

    public string? ConfirmedBy { get; init; }

    public DateTime? ConfirmedAt { get; init; }
}

/// <summary>A point of the check, as it is stored.</summary>
/// <param name="Code">Which.</param>
/// <param name="Count">How many things were found.</param>
/// <param name="Items">The first of them, open ones before confirmed ones.</param>
/// <param name="Confirmed">How many of them were confirmed.</param>
/// <param name="Unread">How many files are there but were not read, for the time was over.</param>
internal sealed record IntegrityFinding(string Code, int Count, IReadOnlyList<IntegrityItem> Items, int Confirmed = 0, int Unread = 0);

/// <summary>What is wrong with a file of a document.</summary>
/// <param name="Detail"><c>no_pdf</c>, <c>no_xml</c>, <c>no_original</c>, <c>no_scan</c> or <see cref="PeriodPass.Changed"/>.</param>
/// <param name="File">Which: <c>PDF</c>, <c>XML</c> or the id of the file; null where the detail says it all.</param>
internal sealed record PaperFlaw(string Detail, string? File = null);

/// <summary>
/// One walk through the documents of a period (S-03): it gathers the findings of the check, the sums and, for a month that is closed, the digest. The documents pass by one after the other, only counts and the
/// first findings stay.
/// </summary>
/// <param name="scope">Who asks.</param>
/// <param name="reading">
/// How long the files of partners are read and held against their hash; the ones after that are only looked for, and counted (<see cref="Unread"/>). Null: all of them are read. Ours lie in the database, which
/// always works out their hash.
/// </param>
internal sealed class PeriodPass(TaxScope scope, TimeSpan? reading = null)
{
    /// <summary>What is wrong with a number.</summary>
    public const string Gap = "gap";

    public const string Order = "order";

    /// <summary>What is wrong with a file. Only one that is missing can be confirmed: a changed one is no longer what was issued.</summary>
    public const string Changed = "changed";

    /// <summary>An attachment of a paper of a partner whose bytes are gone; the confirmation names the file.</summary>
    public const string NoScan = "no_scan";

    /// <summary>How many open things a point names, and how many confirmed ones.</summary>
    public const int MostItems = 20;

    /// <summary>The points a finding of which holds back the closing.</summary>
    public static bool Blocks(string code) => code != IntegrityCodes.Drafts;

    private static readonly string[] Codes = [IntegrityCodes.Numbers, IntegrityCodes.Hashes, IntegrityCodes.Papers, IntegrityCodes.Cases, IntegrityCodes.Drafts];

    private readonly Dictionary<string, (int Count, List<IntegrityItem> Items)> _found = Codes.ToDictionary(c => c, _ => (0, new List<IntegrityItem>()), StringComparer.Ordinal);

    private readonly Dictionary<string, (int Count, List<IntegrityItem> Items)> _confirmed = Codes.ToDictionary(c => c, _ => (0, new List<IntegrityItem>()), StringComparer.Ordinal);

    private ILookup<Guid, IntegrityConfirmation> _confirmations = Array.Empty<IntegrityConfirmation>().ToLookup(c => c.DocumentAppId);

    private Stopwatch? _reading;

    /// <summary>How many files of partners are there but were not read.</summary>
    public int Unread { get; private set; }

    public int Documents { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public decimal Net { get; private set; }

    public decimal Tax { get; private set; }

    public decimal Gross { get; private set; }

    /// <summary>Bills in another currency than the one of the company: in the count, not in the sums.</summary>
    public int OtherCurrency { get; private set; }

    /// <summary>The points in the order of the page.</summary>
    public IReadOnlyList<IntegrityFinding> Findings =>
        [.. Codes.Select(c => new IntegrityFinding(c, _found[c].Count + _confirmed[c].Count, [.. _found[c].Items, .. _confirmed[c].Items], _confirmed[c].Count, c == IntegrityCodes.Papers ? Unread : 0))];

    /// <summary>Whether nothing holds back the closing. What somebody confirmed does not.</summary>
    public bool Passed => _found.All(f => f.Value.Count == 0 || !Blocks(f.Key));

    /// <summary>The whole check of a period.</summary>
    public async Task CheckAsync(DateOnly from, DateOnly to, PeriodDigest? digest, CancellationToken ct)
    {
        // read as MatBiz itself: a document counts whoever may see it, and also when its module was switched off since
        using (scope.Host.RunAs(BizActor.System(scope.RequireCompany())))
        {
            Currency = (await scope.CompanyAsync(ct)).Currency;
            await ReadConfirmationsAsync(ct);
            var archive = scope.Services.GetRequiredService<IDocumentArchive>();
            foreach (var number in await archive.NumbersAsync(from, to, ct))
            {
                Add(
                    IntegrityCodes.Numbers,
                    new IntegrityItem
                    {
                        Number = Range(number.First, number.Last), TypeId = number.TypeId, DocumentId = number.DocumentId, Detail = DetailOf(number), First = number.First, Last = number.Last,
                    },
                    ConfirmationOf(number));
            }

            await foreach (var document in archive.IssuedAsync(from, to, ArchiveParts.Papers | ArchiveParts.Attachments, ct))
            {
                Take(document, digest);
                await JudgeAsync(document, ct);
            }

            var drafts = await archive.DraftsAsync(from, to, MostItems, ct);
            _found[IntegrityCodes.Drafts] = (drafts.Count, [.. drafts.Drafts.Select(d => new IntegrityItem { TypeId = d.TypeId, DocumentId = d.Id, Day = d.Day, Partner = d.ContactName })]);
        }
    }

    /// <summary>
    /// Count, sums and digest of a closed month as it stands there now, in the currency it was closed with: the company may count in another one since. In the same walk the files of the documents
    /// (<see cref="MissingFiles"/>); they are not in the digest.
    /// </summary>
    public async Task DigestAsync(DateOnly from, DateOnly to, string currency, PeriodDigest digest, CancellationToken ct)
    {
        using (scope.Host.RunAs(BizActor.System(scope.RequireCompany())))
        {
            Currency = currency;
            await ReadConfirmationsAsync(ct);
            await foreach (var document in scope.Services.GetRequiredService<IDocumentArchive>().IssuedAsync(from, to, ArchiveParts.Papers | ArchiveParts.Attachments, ct))
            {
                Take(document, digest);
                if ((await PaperFlawsAsync(document, ct)).Any(f => ConfirmationOf(document, f) is null))
                {
                    MissingFiles++;
                }
            }
        }
    }

    /// <summary>How many documents of <see cref="DigestAsync"/> have a missing or changed file nobody confirmed.</summary>
    public int MissingFiles { get; private set; }

    /// <summary>What somebody confirmed before; read once per walk.</summary>
    private async Task ReadConfirmationsAsync(CancellationToken ct) =>
        _confirmations = (await scope.Db.IntegrityConfirmation.AsNoTracking().OrderBy(c => c.Id).ToListAsync(ct)).ToLookup(c => c.DocumentAppId);

    /// <summary>
    /// The confirmation of exactly this finding: the same range, period and numbers. A gap that is wider now, or another one, has none. The counters say it, for the pattern of the range may have changed since.
    /// </summary>
    private IntegrityConfirmation? ConfirmationOf(NumberFinding number) => _confirmations[number.DocumentId].FirstOrDefault(c => IsAbout(c, number));

    internal static bool IsAbout(IntegrityConfirmation c, NumberFinding number) =>
        c.Code == IntegrityCodes.Numbers && c.Detail == DetailOf(number) && c.DocumentAppId == number.DocumentId && c.NumberRange == number.Range && c.NumberPeriod == number.Period
        && (number.FirstCounter is null ? c.First == number.First && c.Last == number.Last : c.FirstCounter == number.FirstCounter && c.LastCounter == number.LastCounter);

    /// <summary>The confirmation of a missing file. A document that is not what was issued has none, whatever anybody wrote before.</summary>
    private IntegrityConfirmation? ConfirmationOf(ArchivedDocument document, PaperFlaw flaw) =>
        document.IsIntact ? _confirmations[document.Id].FirstOrDefault(c => c.Code == IntegrityCodes.Papers && c.Detail == flaw.Detail && c.File == flaw.File) : null;

    internal static string DetailOf(NumberFinding number) => number.Flaw == NumberFlaw.Order ? Order : Gap;

    internal static string Range(string first, string last) => first == last ? first : first + " \u2013 " + last;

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
        IntegrityItem Item(string? detail = null) => new() { Number = document.Number ?? document.PartnerNumber, TypeId = document.TypeId, DocumentId = document.Id, Detail = detail, IsChanged = !document.IsIntact };
        if (!document.IsIntact)
        {
            Add(IntegrityCodes.Hashes, Item());
        }

        if (document.ShowPrices && document.Lines.Any(l => l.Kind == DocumentLineKind.Item && l.TaxCase is null))
        {
            Add(IntegrityCodes.Cases, Item());
        }

        // one line for a document: what is still open, else what was confirmed
        var flaws = await PaperFlawsAsync(document, ct);
        if (flaws.Count > 0)
        {
            var flaw = flaws.FirstOrDefault(f => ConfirmationOf(document, f) is null) ?? flaws[0];
            Add(IntegrityCodes.Papers, Item(flaw.Detail) with { First = flaw.Detail == NoScan ? flaw.File : null }, ConfirmationOf(document, flaw));
        }
    }

    /// <summary>
    /// What is wrong with the papers of a document, a changed one first. The paper of a partner is the file it came as, and what somebody attached to it; one that was typed in has none, and nobody can miss it here.
    /// </summary>
    internal async Task<IReadOnlyList<PaperFlaw>> PaperFlawsAsync(ArchivedDocument document, CancellationToken ct)
    {
        if (document.Papers.Any(p => !p.IsIntact))
        {
            return [new PaperFlaw(Changed)];
        }

        if (!document.IsReceived)
        {
            return document.Papers.All(p => p.Kind != DocumentArtifactKind.Pdf) ? [new PaperFlaw("no_pdf", "PDF")]
                : document.EInvoice != EInvoiceFormat.None && document.Papers.All(p => p.Kind != DocumentArtifactKind.Xml) ? [new PaperFlaw("no_xml", "XML")]
                : [];
        }

        var flaws = new List<PaperFlaw>();
        var (id, hash) = OriginalOf(document);
        if (id != Guid.Empty && await FileFlawAsync(id, hash, "no_original", ct) is { } original)
        {
            flaws.Add(original);
        }

        foreach (var attachment in document.Attachments.Where(a => a.FileId != id))
        {
            if (await FileFlawAsync(attachment.FileId, attachment.Sha256, NoScan, ct) is { } scan)
            {
                flaws.Add(scan);
            }
        }

        return [.. flaws.OrderBy(f => f.Detail != Changed)];
    }

    /// <summary>What is wrong with a stored file: its bytes are gone, or they are not the ones that came in. As long as there is time they are read; both hashes in the database say nothing about the disk.</summary>
    private async Task<PaperFlaw?> FileFlawAsync(Guid id, string? hash, string missing, CancellationToken ct)
    {
        var files = scope.Services.GetRequiredService<IFiles>();
        if (await files.FindAsync(id, ct) is not { } file)
        {
            return new PaperFlaw(missing, id.ToString());
        }

        var asStored = hash is null || string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase);
        _reading ??= Stopwatch.StartNew();
        if (reading is { } limit && _reading.Elapsed >= limit)
        {
            if ((await files.MissingAsync([id], ct)).Count > 0)
            {
                return new PaperFlaw(missing, id.ToString());
            }

            Unread += asStored ? 1 : 0;
            return asStored ? null : new PaperFlaw(Changed);
        }

        try
        {
            if (await files.OpenAsync(id, ct) is not { } found)
            {
                return new PaperFlaw(missing, id.ToString());
            }

            await using (found.Content)
            {
                return asStored && string.Equals(Convert.ToHexStringLower(await SHA256.HashDataAsync(found.Content, ct)), file.Sha256, StringComparison.OrdinalIgnoreCase) ? null : new PaperFlaw(Changed);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // a disk that does not give its bytes back: nobody can say that they are the ones that came in
            return new PaperFlaw(Changed);
        }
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

    private void Add(string code, IntegrityItem item, IntegrityConfirmation? confirmation = null)
    {
        var found = confirmation is null ? _found : _confirmed;
        var (count, items) = found[code];
        if (items.Count < MostItems)
        {
            items.Add(confirmation is null ? item : item with { Reason = confirmation.Reason, ConfirmedBy = confirmation.ConfirmedByName, ConfirmedAt = confirmation.ConfirmedAt });
        }

        found[code] = (count + 1, items);
    }
}
