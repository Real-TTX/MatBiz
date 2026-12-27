using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Transfer;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax.Business;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Tax;

/// <summary>What the tests of closing, checking and exporting (S-03) share.</summary>
internal static class PeriodKit
{
    public static readonly PeriodLockInput April = new(2026, 4);

    public static readonly PeriodLockInput May = new(2026, 5);

    public static Task<T> LocksAsync<T>(this TaxFactory app, BizActor actor, Func<PeriodLockService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<PeriodLockService>()));

    public static Task<PeriodLockDto> LockAsync(this TaxFactory app, BizActor actor, PeriodLockInput month) => app.LocksAsync(actor, l => l.LockAsync(month));

    public static Task<IntegrityDto> CheckMayAsync(this TaxFactory app, BizActor actor) =>
        app.AsAsync(actor, sp => sp.GetRequiredService<IntegrityService>().CheckAsync(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31)));

    public static Task<T> ProcedureAsync<T>(this TaxFactory app, BizActor actor, Func<ProcedureService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<ProcedureService>()));

    public static Task<T> AuditAsync<T>(this TaxFactory app, BizActor actor, Func<AuditExportService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<AuditExportService>()));

    /// <summary>Somebody changes the database itself.</summary>
    public static Task TamperAsync(this TaxFactory app, long company, Func<IQueryable<Document>, KernelDbContext, Task> action) => app.AsAsync(TestActors.Admin(company), sp =>
    {
        var db = sp.GetRequiredService<KernelDbContext>();
        return action(db.Set<Document>(), db);
    });

    /// <summary>Writes the exports that wait, as the worker of a server does.</summary>
    public static Task<int> WriteAsync(this TaxFactory app, long company) =>
        app.AsAsync(BizActor.System(company), sp => sp.GetRequiredService<AuditExportRunner>().RunOpenAsync(CancellationToken.None));

    /// <summary>An export of May that is done.</summary>
    public static async Task<AuditExportDto> ExportMayAsync(this TaxFactory app, long company, BizActor actor)
    {
        var asked = await app.AuditAsync(actor, a => a.CreateAsync(new AuditExportInput(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31))));
        Assert.Equal(1, await app.WriteAsync(company));
        return await app.AuditAsync(actor, a => a.GetAsync(asked.Id));
    }

    /// <summary>The ZIP of an export.</summary>
    public static async Task<ZipArchive> ZipAsync(this TaxFactory app, BizActor actor, Guid export)
    {
        var bytes = await app.AuditAsync(actor, async a =>
        {
            var file = await a.FileAsync(export);
            await using (file.Content)
            {
                using var copy = new MemoryStream();
                await file.Content.CopyToAsync(copy);
                return copy.ToArray();
            }
        });
        return new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
    }

    public static byte[] Bytes(this ZipArchive zip, string name)
    {
        using var content = zip.GetEntry(name)!.Open();
        using var copy = new MemoryStream();
        content.CopyTo(copy);
        return copy.ToArray();
    }

    public static CsvTable Table(this ZipArchive zip, string name) => Csv.Read(zip.Bytes("data/" + name + ".csv"));

    /// <summary>The cells of a column.</summary>
    public static List<string> Column(this CsvTable table, string column)
    {
        var at = table.Headers.ToList().IndexOf(column);
        Assert.True(at >= 0, column);
        return [.. table.Rows.Select(r => r[at])];
    }

    public static string Text(this ZipArchive zip, string name) => Encoding.UTF8.GetString(zip.Bytes(name));

    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
