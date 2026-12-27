using System.Globalization;
using System.IO.Compression;
using System.Text;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents.Archive;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Numbers;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>
/// Writes the ZIP of an export for an auditor (S-03). It walks once through the documents, a portion at a time, and through the payments day by day. It works as MatBiz itself, in one company; the file is
/// kept and the export is done in one step, so there is never half a file.
/// </summary>
internal sealed class AuditExportWriter(TaxScope scope, IntegrityService integrity)
{
    /// <summary>The folder of the tables. Its name is the same in every language, so a program finds it.</summary>
    public const string Data = "data/";

    /// <summary>The folder of the papers, one folder a month.</summary>
    public const string Papers = "documents/";

    /// <summary>After how many documents the run says that it lives.</summary>
    private const int Pulse = 100;

    /// <summary>The columns of the tables; the description names every one of them (<c>tax.Audit.Column.*</c>).</summary>
    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> Columns { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["documents"] =
        [
            "DocumentId", "Type", "TypeName", "Kind", "Number", "NumberRange", "NumberCounter", "PartnerNumber", "DocumentDate", "BookingDate", "SupplyFrom", "SupplyTo", "DueDate", "ContactNumber", "ContactName",
            "ContactCountry", "ContactVatId", "Currency", "Net", "Tax", "Gross", "State", "StateChangedAt", "StateReason", "CounterOf", "Reference", "IssuedAt", "IssuedBy", "Hash", "HashNow", "Intact",
        ],
        ["lines"] =
        [
            "DocumentId", "Number", "Position", "LineKind", "ItemNumber", "Name", "Description", "Quantity", "Unit", "UnitPrice", "DiscountPercent", "Net", "TaxCase", "TaxPercent",
        ],
        ["taxes"] = ["DocumentId", "Number", "TaxCase", "TaxPercent", "Net", "Tax"],
        ["links"] = ["SourceId", "DocumentId", "Link"],
        ["papers"] = ["DocumentId", "Number", "Paper", "File", "Sha256", "Sha256Now", "Intact"],
        ["history"] = ["DocumentId", "Number", "At", "By", "Action", "Summary", "Changes"],
        ["payments"] =
        [
            "PaymentId", "BookingDate", "PaidOn", "BookedAt", "PaymentKind", "Amount", "Fee", "Currency", "Method", "Reference", "ContactNumber", "ContactName", "ReversesId", "OriginId", "Reason", "DocumentId",
            "Number", "AllocationKind", "Allocated",
        ],
        ["supplier-payments"] =
        [
            "PaymentId", "BookingDate", "PaidOn", "PaymentKind", "Amount", "CashDiscount", "Offset", "Currency", "Method", "Reference", "ContactName", "ReversesId", "DocumentId", "Number", "PartnerNumber", "Reason",
        ],
        ["number-ranges"] = ["NumberRange", "RangeName", "Pattern", "Next"],
        ["closed-months"] = ["Year", "Month", "Documents", "Net", "Tax", "Gross", "Currency", "OtherCurrency", "Digest", "PreviousDigest", "LockedAt", "LockedBy"],
        ["check"] = ["Check", "Result", "Count", "Item", "Reason"],
        ["confirmations"] = ["Check", "Finding", "DocumentId", "Number", "BookingDate", "NumberRange", "NumberPeriod", "First", "Last", "Count", "File", "Reason", "ConfirmedAt", "ConfirmedBy"],
    };

    /// <summary>Writes the export <paramref name="row"/> is about and keeps it; false when another run took it over.</summary>
    public async Task<bool> WriteAsync(AuditExport row, CancellationToken ct)
    {
        var pass = new PeriodPass(scope);
        await pass.CheckAsync(row.From, row.To, null, ct);
        if (!await AliveAsync(row, 0, ct))
        {
            return false;
        }

        var check = await integrity.DtoAsync(integrity.RowOf(pass, row.From, row.To), ct);
        await using var zip = new AuditArchive(row.Language);
        var documents = await DocumentsAsync(zip, row, ct);
        if (documents is not { } read)
        {
            return false;
        }

        var count = read.Documents;
        var tables = new List<string> { "documents", "lines", "taxes", "links", "papers", "history" };
        await PaymentsAsync(zip, row, tables, ct);
        await FixedAsync(zip, row, check, tables, ct);
        var versions = await ProcedureAsync(zip, row, ct);
        await zip.AddTextAsync("README.txt", await ReadmeAsync(row, check, tables, versions, read, ct), ct);
        var content = await zip.FinishAsync(ct);
        await using var transaction = await scope.Db.Database.BeginTransactionAsync(ct);
        if (!await AliveAsync(row, count, ct))
        {
            return false;
        }

        var file = await scope.Services.GetRequiredService<IFiles>().SaveMadeAsync(new FileUpload(AuditExportService.FileName(row), content.Length, content), AuditExportService.Purpose, ct);
        var now = scope.Now;
        await scope.Db.AuditExport.Where(e => e.Id == row.Id && e.RunId == row.RunId).ExecuteUpdateAsync(
            s => s.SetProperty(e => e.State, AuditExportState.Done).SetProperty(e => e.FinishedAt, now).SetProperty(e => e.Documents, count).SetProperty(e => e.Files, zip.Files)
                .SetProperty(e => e.HasFindings, !check.Passed).SetProperty(e => e.FileId, file.Id).SetProperty(e => e.FileName, file.FileName).SetProperty(e => e.Size, file.Size)
                .SetProperty(e => e.Sha256, file.Sha256),
            ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>Says that the run lives and how far it is; false when it lost the export to another one.</summary>
    private async Task<bool> AliveAsync(AuditExport row, int documents, CancellationToken ct)
    {
        var now = scope.Now;
        return await scope.Db.AuditExport.Where(e => e.Id == row.Id && e.RunId == row.RunId && e.State == AuditExportState.Running)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.AliveAt, now).SetProperty(e => e.Documents, documents), ct) == 1;
    }

    // ------------------------------------------------------------------------------------------------------------- documents

    /// <summary>The documents with everything about them; how many there are and how many papers of a partner have no file at all, null when the export was lost.</summary>
    private async Task<(int Documents, int WithoutPaper)?> DocumentsAsync(AuditArchive zip, AuditExport row, CancellationToken ct)
    {
        Task<AuditTable> Table(string name) => zip.TableAsync(Data + name + ".csv", Columns[name], ct);
        var (heads, lines, taxes) = (await Table("documents"), await Table("lines"), await Table("taxes"));
        var (links, papers, history) = (await Table("links"), await Table("papers"), await Table("history"));
        var archive = scope.Services.GetRequiredService<IDocumentArchive>();
        var (count, without) = (0, 0);
        await foreach (var d in archive.IssuedAsync(row.From, row.To, ArchiveParts.All, ct))
        {
            var number = d.Number ?? d.PartnerNumber;
            await heads.AddAsync(
                ct, d.Id, d.TypeId, scope.T(d.TypeKey), d.Kind, d.Number, d.NumberRange, d.NumberCounter, d.PartnerNumber, d.DocumentDate, d.BookingDay, d.SupplyDate, d.SupplyDateTo, d.DueDate, d.ContactNumber,
                d.ContactName, d.ContactCountry, d.ContactVatId, d.Currency, d.Net, d.Tax, d.Gross, d.State, d.StateChangedAt, d.StateReason, d.CounterOf, d.Reference, d.IssuedAt, d.IssuedBy, d.Hash,
                d.ComputedHash, d.IsIntact);
            foreach (var l in d.Lines)
            {
                await lines.AddAsync(
                    ct, d.Id, number, l.Position, l.Kind, l.ItemNumber, l.Name, l.Description, l.Quantity, l.Unit, l.UnitPrice, l.DiscountPercent, l.Amount, l.TaxCase, l.TaxCase is null ? null : l.TaxPercent);
            }

            foreach (var t in d.TaxLines)
            {
                await taxes.AddAsync(ct, d.Id, number, t.CaseKey, t.Percent, t.Net, t.Tax);
            }

            foreach (var source in d.Sources)
            {
                await links.AddAsync(ct, source, d.Id, "source");
            }

            if (d.CounterOf is { } original)
            {
                await links.AddAsync(ct, original, d.Id, "counter");
            }

            foreach (var entry in d.History)
            {
                await history.AddAsync(ct, d.Id, number, entry.At, entry.By, entry.Action, entry.Summary, entry.Changes);
            }

            without += await PapersAsync(zip, papers, archive, d, number, ct) ? 0 : 1;
            if (++count % Pulse == 0 && !await AliveAsync(row, count, ct))
            {
                return null;
            }
        }

        return (count, without);
    }

    /// <summary>
    /// The papers of a document. One that is gone or was changed is in the table all the same: the export hides nothing. False for the paper of a partner somebody typed in without any file: it is named too.
    /// </summary>
    private async Task<bool> PapersAsync(AuditArchive zip, AuditTable table, IDocumentArchive archive, ArchivedDocument d, string? number, CancellationToken ct)
    {
        var folder = Papers + d.BookingDay.ToString("yyyy-MM", CultureInfo.InvariantCulture) + "/" + Safe(number ?? "0") + "_";
        foreach (var paper in d.Papers)
        {
            // one after the other: what is written is not held
            if (await archive.PaperAsync(paper.Id, ct) is not { } bytes)
            {
                await table.AddAsync(ct, d.Id, number, paper.Kind, null, paper.Sha256, null, false);
                continue;
            }

            var name = folder + paper.Id.ToString(CultureInfo.InvariantCulture) + (paper.Kind == DocumentArtifactKind.Xml ? ".xml" : ".pdf");
            using var content = new MemoryStream(bytes, writable: false);
            var now = await zip.AddAsync(name, content, CompressionLevel.Fastest, ct);
            await table.AddAsync(ct, d.Id, number, paper.Kind, name, paper.Sha256, now, now == paper.Sha256);
        }

        var (id, hash) = PeriodPass.OriginalOf(d);
        if (id != Guid.Empty)
        {
            await FileAsync("Original", id, hash, d.Id.ToString("N")[20..]);
        }

        // a scan of an invoice that was typed in hangs on it like any other file
        foreach (var attachment in d.Attachments.Where(a => a.FileId != id))
        {
            await FileAsync("Attachment", attachment.FileId, attachment.Sha256, attachment.FileId.ToString("N")[20..]);
        }

        if (d is not { IsReceived: true, Kind: DocumentKind.Regular } || d.Papers.Count > 0 || id != Guid.Empty || d.Attachments.Count > 0)
        {
            return true;
        }

        await table.AddAsync(ct, d.Id, number, "None", null, null, null, null);
        return false;

        async Task FileAsync(string kind, Guid file, string? stored, string place)
        {
            if (await scope.Services.GetRequiredService<IFiles>().OpenAsync(file, ct) is not { } found)
            {
                await table.AddAsync(ct, d.Id, number, kind, null, stored, null, false);
                return;
            }

            await using (found.Content)
            {
                var name = folder + place + Path.GetExtension(found.FileName).ToLowerInvariant();
                var now = await zip.AddAsync(name, found.Content, CompressionLevel.Fastest, ct);
                await table.AddAsync(ct, d.Id, number, kind, name, stored, now, stored is null ? null : string.Equals(stored, now, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    private static string Safe(string text) => string.Concat(text.Take(60).Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-'));

    // ------------------------------------------------------------------------------------------------------------- money

    private async Task PaymentsAsync(AuditArchive zip, AuditExport row, List<string> tables, CancellationToken ct)
    {
        var received = scope.Services.GetRequiredService<IReceivablesReader>();
        var paid = scope.Services.GetRequiredService<IPayablesReader>();
        var incoming = received.Available ? await Table("payments") : null;
        var outgoing = paid.Available ? await Table("supplier-payments") : null;

        // day by day: the readers give a list, and a year of it would be too long
        for (var day = row.From; day <= row.To; day = day.AddDays(1))
        {
            if (incoming is not null)
            {
                foreach (var p in await received.PaymentsAsync(day, day, ct))
                {
                    foreach (var a in p.Allocations.Count == 0 ? [null] : p.Allocations.Cast<AllocationDto?>())
                    {
                        await incoming.AddAsync(
                            ct, p.Id, p.Date, p.PaidOn, p.BookedAt, p.Kind, p.Amount, p.Fee, p.Currency, p.Method, p.Reference, p.ContactNumber, p.ContactName, p.ReversesId, p.OriginId, p.Reason, a?.DocumentAppId,
                            a?.DocumentNumber, a?.Kind, a?.Amount);
                    }
                }
            }

            if (outgoing is not null)
            {
                foreach (var p in await paid.PaymentsAsync(day, day, ct))
                {
                    await outgoing.AddAsync(
                        ct, p.Id, p.Date, p.PaidOn, p.Kind, p.Amount, p.CashDiscount, p.Offset, p.Currency, p.Method, p.Reference, p.SupplierName, p.ReversesId, p.InvoiceId, p.InvoiceNumber, p.ExternalNumber, p.Reason);
                }
            }

            if (day.Day == 1 && !await AliveAsync(row, await scope.Db.AuditExport.Where(e => e.Id == row.Id).Select(e => e.Documents).FirstAsync(ct), ct))
            {
                return;
            }
        }

        async Task<AuditTable> Table(string name)
        {
            tables.Add(name);
            return await zip.TableAsync(Data + name + ".csv", Columns[name], ct);
        }
    }

    // ------------------------------------------------------------------------------------------------------------- what belongs to every export

    private async Task FixedAsync(AuditArchive zip, AuditExport row, IntegrityDto check, List<string> tables, CancellationToken ct)
    {
        var ranges = await Table("number-ranges");
        foreach (var range in await scope.Services.GetRequiredService<NumberRangeService>().ListAsync(ct))
        {
            await ranges.AddAsync(ct, range.Key, range.Label, range.Pattern, range.Next);
        }

        // all of them up to the period: a digest only says something together with the one before it
        var until = row.To.Year * 100 + row.To.Month;
        var months = await Table("closed-months");
        foreach (var l in await scope.Db.PeriodLock.AsNoTracking().Where(l => l.Year * 100 + l.Month <= until).OrderBy(l => l.Year).ThenBy(l => l.Month).ToListAsync(ct))
        {
            await months.AddAsync(ct, l.Year, l.Month, l.Documents, l.Net, l.Tax, l.Gross, l.Currency, l.OtherCurrency, l.Digest, l.PreviousDigest, l.LockedAt, l.LockedByName);
        }

        var points = await Table("check");
        foreach (var point in check.Points)
        {
            await points.AddAsync(ct, point.Code, point.Title, point.Count, null, null);
            foreach (var item in point.Items)
            {
                await points.AddAsync(ct, point.Code, null, null, item.Text, item.Reason);
            }
        }

        // all of the period, also those the check has no room to name
        var confirmations = await Table("confirmations");
        await foreach (var c in scope.Db.IntegrityConfirmation.AsNoTracking().Where(c => c.Day >= row.From && c.Day <= row.To).OrderBy(c => c.Id).AsAsyncEnumerable().WithCancellation(ct))
        {
            await confirmations.AddAsync(
                ct, c.Code, c.Detail, c.DocumentAppId, c.DocumentNumber, c.Day, c.NumberRange, c.NumberPeriod, c.First.Length == 0 ? null : c.First, c.Last.Length == 0 ? null : c.Last, c.Count, c.File, c.Reason,
                c.ConfirmedAt, c.ConfirmedByName);
        }

        async Task<AuditTable> Table(string name)
        {
            tables.Add(name);
            return await zip.TableAsync(Data + name + ".csv", Columns[name], ct);
        }
    }

    /// <summary>
    /// The versions of the procedure documentation that held on a day of the period; how many there are. When there was none yet the first later one goes along, and <c>Later</c> says since when it holds.
    /// </summary>
    private async Task<(int Count, DateOnly? Later)> ProcedureAsync(AuditArchive zip, AuditExport row, CancellationToken ct)
    {
        var versions = await scope.Db.ProcedureVersion.AsNoTracking().Where(v => v.ValidFrom <= row.To).OrderBy(v => v.Number).ToListAsync(ct);
        DateOnly? later = null;
        if (versions.Count == 0 && await scope.Db.ProcedureVersion.AsNoTracking().OrderBy(v => v.Number).FirstOrDefaultAsync(ct) is { } first)
        {
            versions = [first];
            later = first.ValidFrom;
        }

        var files = scope.Services.GetRequiredService<IFiles>();
        var count = 0;
        for (var i = 0; i < versions.Count; i++)
        {
            // a version holds until the day before the next one
            if (i + 1 < versions.Count && versions[i + 1].ValidFrom <= row.From)
            {
                continue;
            }

            if (await files.OpenAsync(versions[i].FileId, ct) is { } file)
            {
                await using (file.Content)
                {
                    await zip.AddAsync("procedure/" + versions[i].Number.ToString("000", CultureInfo.InvariantCulture) + ".pdf", file.Content, CompressionLevel.Fastest, ct);
                }

                count++;
            }
        }

        return (count, later);
    }

    /// <summary>The description: what is in the export, every table and every column, in the language of the one who asked.</summary>
    private async Task<string> ReadmeAsync(AuditExport row, IntegrityDto check, IReadOnlyList<string> tables, (int Count, DateOnly? Later) versions, (int Documents, int WithoutPaper) read, CancellationToken ct)
    {
        var culture = HomeClock.CultureOf(row.Language);
        var company = await scope.CompanyAsync(ct);
        var text = new StringBuilder();
        void Line(string line = "") => text.Append(line).Append('\n');
        Line(scope.T("tax.Audit.Readme.Title", company.Name));
        Line(scope.T("tax.Audit.Readme.Period", row.From.ToString("d", culture), row.To.ToString("d", culture)));
        Line(scope.T("tax.Audit.Readme.Made", row.CreatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), scope.Services.GetRequiredService<Kernel.Hosting.IInstallation>().Version ?? "\u2013"));
        Line(scope.T("tax.Audit.Readme.Documents", read.Documents.ToString("N0", culture)));
        var confirmed = check.Points.Sum(p => p.Confirmed);
        Line(scope.T(!check.Passed ? "tax.Audit.Readme.Findings" : confirmed > 0 ? "tax.Audit.Readme.NoneOpen" : "tax.Audit.Readme.Passed"));
        if (confirmed > 0)
        {
            Line(scope.T("tax.Audit.Readme.Confirmed", confirmed.ToString("N0", culture)));
        }

        if (read.WithoutPaper > 0)
        {
            Line(scope.T("tax.Audit.Readme.WithoutPaper", read.WithoutPaper.ToString("N0", culture)));
        }

        Line(versions switch
        {
            { Count: 0 } => scope.T("tax.Audit.Readme.NoProcedure"),
            { Later: { } since } => scope.T("tax.Audit.Readme.LaterProcedure", since.ToString("d", culture)),
            _ => scope.T("tax.Audit.Readme.Procedure"),
        });
        Line();
        Line(scope.T("tax.Audit.Readme.Folders"));
        Line();
        Line(scope.T("tax.Audit.Readme.Format"));
        foreach (var table in tables)
        {
            Line();
            Line(Data + table + ".csv \u2013 " + scope.T("tax.Audit.Table." + table));
            foreach (var column in Columns[table])
            {
                Line("  " + column + ": " + scope.T("tax.Audit.Column." + column));
            }
        }

        return text.ToString();
    }
}
