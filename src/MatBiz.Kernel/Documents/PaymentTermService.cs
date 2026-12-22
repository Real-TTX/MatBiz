using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Kernel.Documents;

/// <summary>The payment terms of the company of the one who acts (V-04): every member reads them, changing them needs the right to manage the company.</summary>
public interface IPaymentTerms
{
    /// <summary>The terms in their order; a company that never had any gets the four of the start first.</summary>
    Task<IReadOnlyList<PaymentTermDto>> ListAsync(CancellationToken ct = default);

    /// <summary>Creates or changes a term (<c>conflict</c> when <paramref name="revision"/> is not the stored one); a default ends every other default.</summary>
    Task<PaymentTermDto> SaveAsync(PaymentTermInput input, long? revision, CancellationToken ct = default);

    /// <summary>Deletes a term (documents keep their days: they copied them).</summary>
    Task DeleteAsync(Guid appId, CancellationToken ct = default);
}

/// <summary><see cref="IPaymentTerms"/> over <c>kernel.PaymentTerm</c>.</summary>
internal sealed class PaymentTermService(IBizHost host, KernelDbContext db, ICompanyReader companies) : IPaymentTerms
{
    /// <summary>The terms a company starts with: the key of the name, net days, cash discount and its days, whether it is the default.</summary>
    internal static readonly (string NameKey, int NetDays, decimal Percent, int Days, bool IsDefault)[] Start =
    [
        ("doc.PaymentTerm.Immediate", 0, 0m, 0, false),
        ("doc.PaymentTerm.Net14", 14, 0m, 0, true),
        ("doc.PaymentTerm.Net30", 30, 0m, 0, false),
        ("doc.PaymentTerm.Net14Cash2", 14, 2m, 7, false),
    ];

    public async Task<IReadOnlyList<PaymentTermDto>> ListAsync(CancellationToken ct = default)
    {
        RequireCompany();
        if (!await AnyAsync(ct))
        {
            await StartAsync(ct);
        }

        return await db.Set<PaymentTerm>().AsNoTracking()
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new PaymentTermDto(t.AppId, t.Name, t.NetDays, t.CashDiscountPercent, t.CashDiscountDays, t.IsDefault, t.SortOrder, t.Revision))
            .ToListAsync(ct);
    }

    /// <summary>
    /// The terms of the start, once per company: whoever reads first holds the company's lock until its rows are there, a second first read
    /// waits for it and finds them.
    /// </summary>
    private async Task StartAsync(CancellationToken ct)
    {
        var language = (await companies.CurrentAsync(ct)).Language;
        var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        await using (own)
        {
            var key = $"{db.DatabaseSchema}.PaymentTerm:{host.Actor.CompanyId}";
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
            if (await AnyAsync(ct))
            {
                return;
            }

            var order = 0;
            foreach (var (nameKey, netDays, percent, days, isDefault) in Start)
            {
                db.Add(new PaymentTerm
                {
                    Name = Text.In(language, nameKey),
                    NetDays = netDays,
                    CashDiscountPercent = percent,
                    CashDiscountDays = days,
                    IsDefault = isDefault,
                    SortOrder = order += 10,
                });
            }

            await db.SaveChangesAsync(ct);
            if (own is not null)
            {
                await own.CommitAsync(ct);
            }
        }
    }

    /// <summary>Whether the company ever had a term, also a deleted one.</summary>
    private Task<bool> AnyAsync(CancellationToken ct) => db.Set<PaymentTerm>().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(ct);

    public async Task<PaymentTermDto> SaveAsync(PaymentTermInput input, long? revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireCompany();
        host.Actor.Demand(KernelRights.CompanyManage);
        var name = input.Name?.Trim();
        Check(!string.IsNullOrEmpty(name), nameof(PaymentTermInput.Name), "required", "doc.Error.NameRequired");
        Check(name!.Length <= PaymentTerm.NameLength, nameof(PaymentTermInput.Name), "too_long", "doc.Error.TooLong", PaymentTerm.NameLength);
        Check(input.NetDays is >= 0 and <= 365, nameof(PaymentTermInput.NetDays), "invalid", "doc.Error.Days");
        Check(input.CashDiscountPercent is >= 0m and <= 100m, nameof(PaymentTermInput.CashDiscountPercent), "invalid", "doc.Error.Percent");
        Check(input.CashDiscountDays >= 0 && input.CashDiscountDays <= input.NetDays, nameof(PaymentTermInput.CashDiscountDays), "invalid", "doc.Error.CashDays");

        // a deleted term saved again with its id comes back
        var term = input.Id is { } id ? await db.Set<PaymentTerm>().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).FirstOrDefaultAsync(t => t.AppId == id, ct) : null;
        if (term is { UpdateState: UpdateState.Deleted })
        {
            term.UpdateState = UpdateState.Updated;
            term.SortOrder = input.SortOrder ?? term.SortOrder;
        }
        else if (term is null)
        {
            var last = await db.Set<PaymentTerm>().MaxAsync(t => (int?)t.SortOrder, ct) ?? 0;
            term = new PaymentTerm { AppId = input.Id ?? Guid.Empty, SortOrder = input.SortOrder ?? last + 10 };
            db.Add(term);
        }
        else
        {
            db.ExpectRevision(term, revision ?? input.Revision);
            term.SortOrder = input.SortOrder ?? term.SortOrder;
        }

        term.Name = name;
        term.NetDays = input.NetDays;
        term.CashDiscountPercent = Domain.Rounding.Commercial(input.CashDiscountPercent, 2);
        term.CashDiscountDays = input.CashDiscountDays;
        term.IsDefault = input.IsDefault;
        if (input.IsDefault)
        {
            foreach (var other in await db.Set<PaymentTerm>().Where(t => t.IsDefault && t.AppId != term.AppId).ToListAsync(ct))
            {
                other.IsDefault = false;
            }
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_PaymentTerm_AppId" })
        {
            // the id is taken where this company cannot see it: by another one
            throw new BizException("invalid", "doc.Error.IdTaken") { Field = nameof(PaymentTermInput.Id) };
        }

        return new PaymentTermDto(term.AppId, term.Name, term.NetDays, term.CashDiscountPercent, term.CashDiscountDays, term.IsDefault, term.SortOrder, term.Revision);
    }

    public async Task DeleteAsync(Guid appId, CancellationToken ct = default)
    {
        RequireCompany();
        host.Actor.Demand(KernelRights.CompanyManage);
        var term = await db.Set<PaymentTerm>().FirstOrDefaultAsync(t => t.AppId == appId, ct) ?? throw new BizException("not_found", "doc.Error.PaymentTermNotFound");
        db.Remove(term);
        await db.SaveChangesAsync(ct);
    }

    private void RequireCompany()
    {
        if (host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }
    }

    private static void Check(bool ok, string field, string code, string textKey, params object[] args)
    {
        if (!ok)
        {
            throw new BizException(code, textKey, args) { Field = field };
        }
    }
}
