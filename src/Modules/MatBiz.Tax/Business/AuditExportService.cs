using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Rights;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>
/// The export for an auditor (S-03): everything that was issued and booked in a period, with the papers, the hashes, the closed months and the procedure documentation, in one ZIP. A period can hold a year of
/// a large company, so it is written in the background (<see cref="AuditExportWorker"/>); what is there afterwards is whole, or there is nothing.
/// </summary>
public sealed class AuditExportService
{
    /// <summary>The purpose of the file (<see cref="IFiles"/>).</summary>
    public const string Purpose = "audit-export";

    /// <summary>The kind of the record in the audit log.</summary>
    public const string RecordType = "tax.auditExport";

    /// <summary>The key of the role for an auditor.</summary>
    public const string AuditorRole = "auditor";

    private readonly TaxScope _scope;
    private readonly AuditExportSignal _signal;

    internal AuditExportService(TaxScope scope, AuditExportSignal signal)
    {
        _scope = scope;
        _signal = signal;
    }

    /// <summary>Asks for an export of a period; it is written in the background. The same call again (<see cref="AuditExportInput.Id"/>) gives the same export.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>range_invalid</c> (more than a year), <c>export_running</c> (one at a time), <c>conflict</c> (the id is one of another period).</exception>
    public async Task<AuditExportDto> CreateAsync(AuditExportInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        Demand();
        IntegrityService.RequireRange(input.From, input.To);
        AuditExport row;
        await using (var transaction = await _scope.Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.Db.LockAllAsync<AuditExport>(ct);
            if (input.Id is { } id && await _scope.Db.AuditExport.AsNoTracking().FirstOrDefaultAsync(e => e.AppId == id, ct) is { } there)
            {
                return there.From == input.From && there.To == input.To ? Dto(there) : throw new BizConflictException(there.Revision);
            }

            if (await _scope.Db.AuditExport.AnyAsync(e => e.State == AuditExportState.Waiting || e.State == AuditExportState.Running, ct))
            {
                throw new BizException("export_running", "tax.Audit.Error.Running");
            }

            row = new AuditExport
            {
                AppId = input.Id ?? Guid.CreateVersion7(), From = input.From, To = input.To, State = AuditExportState.Waiting, Language = _scope.Language, CreatedAt = _scope.Now,
                CreatedBy = _scope.Actor.PersonId, CreatedByName = _scope.Actor.PersonId is null ? null : _scope.Actor.DisplayName,
            };
            _scope.Db.Add(row);
            await _scope.Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        // it is under way by now: that the caller hung up takes neither the entry nor the start away
        await LogAsync("export", row, "tax.Audit.Log.Asked");
        _signal.Raise(_scope.RequireCompany());
        return Dto(row);
    }

    /// <summary>The exports, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<AuditExportDto>> ListAsync(PageQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        Demand();
        var page = query.Normalized();
        var total = await _scope.Db.AuditExport.CountAsync(ct);
        var rows = await _scope.Db.AuditExport.AsNoTracking().OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        return new PageResult<AuditExportDto>([.. rows.Select(Dto)], total, total, page.Page, page.PageSize);
    }

    /// <summary>One export: where it stands.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<AuditExportDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        Demand();
        return Dto(await _scope.Db.AuditExport.AsNoTracking().FirstOrDefaultAsync(e => e.AppId == id, ct) ?? throw TaxScope.NotFound());
    }

    /// <summary>The ZIP of an export that is done; the caller disposes it. Who takes it away is noted.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c> (also while it is being written and when it failed).</exception>
    public async Task<FileContent> FileAsync(Guid id, CancellationToken ct = default)
    {
        Demand();
        var row = await _scope.Db.AuditExport.AsNoTracking().FirstOrDefaultAsync(e => e.AppId == id && e.State == AuditExportState.Done, ct) ?? throw TaxScope.NotFound();
        var file = await _scope.Services.GetRequiredService<IFiles>().OpenAsync(row.FileId!.Value, ct) ?? throw TaxScope.NotFound();
        await LogAsync("export", row, "tax.Audit.Log.Taken");
        return file;
    }

    /// <summary>
    /// What an auditor needs beside the rights of a viewer. Not the audit log of the company (<see cref="KernelRights.AuditRead"/>): it shows every kind of record, staff with their times too. The history of a document,
    /// a contact and an item stands on its page and needs only the right to read it; the export has <c>history.csv</c>.
    /// </summary>
    private static readonly string[] AlsoForAuditors = [TaxModule.Audit, Contracts.Bank.BankRights.Read, Contracts.Accounting.AccountingRights.Read];

    /// <summary>
    /// The modules whose books an auditor reads. A list of what is in, never of what is out: a module that comes later may say who worked when (projects, service orders) or keep files of any
    /// kind (documents), and nobody would think of this role.
    /// </summary>
    private static readonly string[] ForAuditors =
    [
        ModuleIds.Contacts, ModuleIds.Items, ModuleIds.Sales, ModuleIds.Invoicing, ModuleIds.Payments, ModuleIds.Purchasing, ModuleIds.Stock, ModuleIds.Used, ModuleIds.Tracking,
        ModuleIds.Subscriptions, ModuleIds.Pos, ModuleIds.Production, ModuleIds.Reports, ModuleIds.Tax,
    ];

    /// <summary>Whether the one who acts may make the role for an auditor, and it is not there yet.</summary>
    public async Task<bool> CanMakeRoleAsync(CancellationToken ct = default) =>
        _scope.Actor.Has(KernelRights.RolesManage) && (await _scope.Services.GetRequiredService<RoleService>().ListAsync(ct)).All(r => r.Key != AuditorRole);

    /// <summary>
    /// Makes the role for an auditor: it reads what viewers read in the modules of the books, the movements of the bank and the journal, and exports for the audit. It changes nothing, and everything else stays closed. The one that is there is the answer to a second call.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>: who may not manage roles.</exception>
    public async Task<RoleDto> MakeRoleAsync(CancellationToken ct = default)
    {
        _scope.RequireCompany();
        var roles = _scope.Services.GetRequiredService<RoleService>();
        if ((await roles.ListAsync(ct)).FirstOrDefault(r => r.Key == AuditorRole) is { } there)
        {
            return there;
        }

        var role = await roles.SaveAsync(new RoleInput { Key = AuditorRole, Name = _scope.T("tax.Audit.Role"), Description = _scope.T("tax.Audit.Role.Description") }, null, ct);
        var catalog = _scope.Services.GetRequiredService<IModules>().RightsOf(_scope.RequireCompany());
        string[] rights =
        [
            .. catalog.Where(r => (r.Level == RightLevel.Viewer && ForAuditors.Contains(r.Key.Split('.')[0], StringComparer.Ordinal)) || AlsoForAuditors.Contains(r.Key, StringComparer.Ordinal))
                .Select(r => r.Key),
        ];
        return await roles.SetRightsAsync(role.Id, rights, role.Revision, ct);
    }

    private void Demand()
    {
        _scope.Demand(TaxModule.Read);
        _scope.Demand(TaxModule.Audit);
    }

    private Task LogAsync(string action, AuditExport row, string key)
    {
        string Day(DateOnly day) => day.ToString("d", HomeClock.CultureOf(_scope.Language));
        return _scope.Services.GetRequiredService<IAuditLog>().WriteAsync(action, new RecordRef(RecordType, row.AppId), _scope.T(key, Day(row.From), Day(row.To)), CancellationToken.None);
    }

    private AuditExportDto Dto(AuditExport row) => new()
    {
        Id = row.AppId, From = row.From, To = row.To, State = row.State, CreatedAt = DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc), CreatedBy = row.CreatedByName,
        FinishedAt = row.FinishedAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null, Documents = row.Documents, Files = row.Files, FileName = row.FileName, Size = row.Size, Sha256 = row.Sha256,
        HasFindings = row.HasFindings, Error = row.State == AuditExportState.Failed ? _scope.T("tax.Audit.Error.Failed") : null,
    };

    internal static string FileName(AuditExport row) => string.Create(CultureInfo.InvariantCulture, $"MatBiz_{row.From:yyyyMMdd}_{row.To:yyyyMMdd}.zip");
}
