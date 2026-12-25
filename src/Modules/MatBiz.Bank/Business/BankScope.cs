using System.Data;
using System.Globalization;
using MatBiz.Bank.Data;
using MatBiz.Contracts;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Bank.Business;

/// <summary>
/// What the services of the module share in one call: the database, who acts and what they may see, today in the company, the settings, and the lock of a movement.
/// The contracts of other modules are asked for when they are needed: which one answers depends on the company that acts.
/// </summary>
internal sealed class BankScope(IServiceProvider services, BankDbContext db, IBizHost host, ICompanyClock clock, IModuleSettings<BankModule> settings)
{
    /// <summary>The right of the module invoicing to read what invoices ask for.</summary>
    public const string ReadInvoices = "invoicing.read";

    /// <summary>The right of the module payments to book what customers pay.</summary>
    public const string RecordPayments = "payments.record";

    /// <summary>The right of the module payments to read, needed for its proposals.</summary>
    public const string ReadPayments = "payments.read";

    /// <summary>The right of the module contacts to read their names.</summary>
    public const string ReadContacts = "contacts.read";

    /// <summary>How long a call waits for another one at the same movement.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    public BankDbContext Db => db;

    public IBizHost Host => host;

    public BizActor Actor => host.Actor;

    public DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    /// <summary>Whether clear matches are booked without asking.</summary>
    public bool AutoMatch => settings.GetBool(BankModule.AutoMatchKey);

    public T Service<T>()
        where T : notnull => services.GetRequiredService<T>();

    /// <summary>Whether the one who acts may see what movements paid of <paramref name="kind"/>.</summary>
    public bool Sees(BankItemKind kind) => Actor.Has(kind == BankItemKind.Invoice ? ReadInvoices : PurchasingRights.InvoicesRead);

    /// <summary>Whether the one who acts may book on <paramref name="kind"/>.</summary>
    public bool Books(BankItemKind kind) => Sees(kind) && Actor.Has(kind == BankItemKind.Invoice ? RecordPayments : PurchasingRights.InvoicesPay);

    /// <summary>Stops a call without a company.</summary>
    public long RequireCompany() => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>Stops a call without a company or without one of <paramref name="rights"/>.</summary>
    public void Demand(params string[] rights)
    {
        RequireCompany();
        foreach (var right in rights)
        {
            Actor.Demand(right);
        }
    }

    /// <summary>Stops a call of somebody who may not book on <paramref name="kind"/>.</summary>
    public void DemandBooking(BankItemKind kind)
    {
        if (kind == BankItemKind.Invoice)
        {
            Demand(ReadInvoices, RecordPayments);
        }
        else
        {
            Demand(PurchasingRights.InvoicesRead, PurchasingRights.InvoicesPay);
        }
    }

    public Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    public async Task<string> CompanyCurrencyAsync(CancellationToken ct) => (await Service<ICompanyReader>().CurrentAsync(ct)).Currency;

    /// <summary>
    /// Holds the movement <paramref name="id"/> until the result is disposed: assigning books in two databases one after the other, so no transaction can hold it. The
    /// lock belongs to the connection, which stays open; when the process dies, it is free at once.
    /// </summary>
    /// <exception cref="BizException"><c>busy</c>: somebody else holds it for too long.</exception>
    public async Task<IAsyncDisposable> HoldAsync(Guid id, CancellationToken ct)
    {
        var key = db.DatabaseSchema + ":" + db.CurrentCompanyId.ToString(CultureInfo.InvariantCulture) + ":" + id.ToString("N");
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var until = Environment.TickCount64 + (long)Patience.TotalMilliseconds;
            for (var pause = 20; !await ScalarAsync("SELECT pg_try_advisory_lock(hashtextextended(@key, 0))", key, ct); pause = Math.Min(pause * 2, 250))
            {
                if (Environment.TickCount64 > until)
                {
                    throw new BizException("busy", "bank.Error.Busy");
                }

                await Task.Delay(pause, ct);
            }
        }
        catch
        {
            await db.Database.CloseConnectionAsync();
            throw;
        }

        return new Hold(this, key);
    }

    private async Task<bool> ScalarAsync(string sql, string key, CancellationToken ct)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        var parameter = command.CreateParameter();
        (parameter.ParameterName, parameter.Value, parameter.DbType) = ("key", key, DbType.String);
        command.Parameters.Add(parameter);
        return await command.ExecuteScalarAsync(ct) is true;
    }

    private sealed class Hold(BankScope scope, string key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await scope.ScalarAsync("SELECT pg_advisory_unlock(hashtextextended(@key, 0))", key, CancellationToken.None);
            }
            catch (System.Data.Common.DbException)
            {
                // the connection is gone, and the lock with it
            }
            finally
            {
                await scope.Db.Database.CloseConnectionAsync();
            }
        }
    }
}

/// <summary>Texts of a form and of a sentence: trimmed, checked, written for a person.</summary>
internal static class BankText
{
    /// <summary>A text trimmed; null when empty.</summary>
    /// <exception cref="BizException"><c>too_long</c> at <paramref name="field"/>.</exception>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is not null && clean.Length > max ? throw new BizException("too_long", "bank.Error.TooLong", max) { Field = field } : clean;
    }

    /// <summary>A day as the language writes it.</summary>
    public static string Day(DateOnly day, string language) => day.ToString("d", HomeClock.CultureOf(language));

    /// <summary>An amount of money as the language writes it.</summary>
    public static string Money(decimal amount, string currency, string language) => HomeClock.Money(amount, currency, HomeClock.CultureOf(language));

    /// <summary>The code of a text key for programs: <c>bank.problem.BadDate</c> is <c>bad_date</c>.</summary>
    public static string Code(string textKey)
    {
        var name = textKey[(textKey.LastIndexOf('.') + 1)..];
        return string.Concat(name.Select((c, i) => char.IsUpper(c) ? (i == 0 ? string.Empty : "_") + char.ToLowerInvariant(c) : c.ToString()));
    }

    /// <summary>A problem of a file for programs and people.</summary>
    public static StatementProblemDto Problem(string problem, string language)
    {
        var (key, arguments) = Domain.Banking.StatementProblem.Split(problem);
        return new StatementProblemDto(Code(key), Text.In(language, key, [.. arguments]));
    }
}
