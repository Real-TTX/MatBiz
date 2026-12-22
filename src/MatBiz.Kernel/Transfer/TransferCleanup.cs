using MatBiz.Contracts.Transfer;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Transfer;

/// <summary>
/// Removes uploaded files that were not imported (a job of the kernel, every six hours per company, as its system): the file of an import older than
/// <see cref="Keep"/> (the import becomes <see cref="ImportJobStatus.Failed"/> unless it is done), and a file below the company's folder that no
/// import names and that is older than <see cref="Keep"/> (left behind by a crash). The imports themselves stay.
/// </summary>
public sealed class TransferCleanup : IModuleJob
{
    /// <summary>How long an uploaded file waits for its import.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(7);

    /// <summary>How often the job runs.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromHours(6);

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;

    // the context is internal, so the constructor is too: TransferServices registers a factory
    internal TransferCleanup(IBizHost host, KernelDbContext db)
    {
        _host = host;
        _db = db;
    }

    /// <summary>Removes what waited too long in the company of the one who acts.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        if (_host.Actor.CompanyId is not { } company)
        {
            return;
        }

        var now = _host.Clock.GetUtcNow().UtcDateTime;
        var before = now - Keep;
        var store = new TransferStore(_host.DataDirectory);
        var old = await _db.Set<ImportJob>().Where(j => j.StorageKey != null && j.CreateDate < before).ToListAsync(ct);
        foreach (var job in old)
        {
            store.Delete(company, job.StorageKey);
            job.StorageKey = null;
            if (job.Status != ImportJobStatus.Completed)
            {
                job.Status = ImportJobStatus.Failed;
                job.CompletedAt = now;
            }
        }

        await _db.SaveChangesAsync(ct);

        var kept = (await _db.Set<ImportJob>().AsNoTracking().Where(j => j.StorageKey != null).Select(j => j.StorageKey!).ToListAsync(ct))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var (key, written) in store.FilesOf(company))
        {
            if (!kept.Contains(key) && written < before)
            {
                store.Delete(company, key);
            }
        }
    }
}
