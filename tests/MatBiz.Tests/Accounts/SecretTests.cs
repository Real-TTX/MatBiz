using System.Collections.Concurrent;
using System.Data.Common;
using System.Reflection;
using MatBiz.Contracts.Accounts;
using MatBiz.Host.Accounts;
using MatBiz.Host.Data;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Audit;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Accounts;

/// <summary>No hash, secret or code leaves the accounts: not in a DTO, not in the audit log (K-03).</summary>
public sealed class SecretTests
{
    private static readonly string[] SecretWords = ["Hash", "Secret", "Password", "Token", "Code"];

    [DatabaseFact]
    public async Task No_hash_secret_or_code_is_in_a_DTO_or_in_the_audit_record()
    {
        // the DTOs of the accounts carry no such value (a flag such as HasPassword is fine)
        var leaks = typeof(AccountDto).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(AccountDto).Namespace)
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => (Type: t, Property: p)))
            .Where(x => x.Property.PropertyType != typeof(bool) && SecretWords.Any(w => x.Property.Name.Contains(w, StringComparison.Ordinal)))
            .Select(x => $"{x.Type.Name}.{x.Property.Name}")
            .ToList();
        Assert.Empty(leaks);

        // what an account goes through, with a test sink that keeps every audit record
        var sink = new KeepingSink();
        await using var app = BizFactory.With(services => services.AddScoped<IAuditSink>(_ => sink));
        var account = await app.CreateAccountAsync();
        var (secret, codes) = await app.EnableSecondStepAsync(account);
        await app.AsAsync(TestActors.Member(account.PersonId), sp => sp.GetRequiredService<IAccounts>().ChangeOwnPasswordAsync(account.Password, "Neues-Kennwort-1"));
        await app.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<IAccounts>().SetPasswordAsync(account.AppId, "Noch-ein-Kennwort-2"));
        await app.AsAsync(TestActors.Member(account.PersonId), sp => sp.GetRequiredService<TwoFactorService>().NewRecoveryCodesAsync());
        await app.EnsureAdministratorAsync();
        var client = app.NewClient();
        using (await client.PostLoginAsync(account.Email, "Noch-ein-Kennwort-2"))
        using (var signedIn = await client.PostCodeAsync(app.Code(secret)))
        {
            Assert.Equal(System.Net.HttpStatusCode.Redirect, signedIn.StatusCode);
        }

        var stored = await app.InScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<HostDbContext>();
            var row = await db.Account.Include(a => a.Totp).ThenInclude(t => t!.RecoveryCodes).AsNoTracking().SingleAsync(a => a.Id == account.PersonId);
            return new List<string> { row.PasswordHash!, row.Totp!.Secret }.Concat(row.Totp.RecoveryCodes.Select(r => r.CodeHash)).ToList();
        });
        string[] forbidden = [.. stored, secret, .. codes, account.Password, "Neues-Kennwort-1", "Noch-ein-Kennwort-2"];

        var records = sink.Records.Where(r => r.EntityType.StartsWith("host.", StringComparison.Ordinal)).ToList();
        Assert.Contains(records, r => r.EntityType == "host.account");
        Assert.Contains(records, r => r.EntityType == "host.accountTotp");
        Assert.DoesNotContain(records, r => r.EntityType is "host.accountRecoveryCode" or "host.accountSession");
        var fields = records.SelectMany(r => r.Changes).ToList();
        Assert.DoesNotContain(fields, c => c.Field is "PasswordHash" or "Secret" or "CodeHash" or "Token");
        Assert.DoesNotContain(fields, c => forbidden.Any(f => f.Length > 0 && ((c.Old?.Contains(f, StringComparison.Ordinal) ?? false) || (c.New?.Contains(f, StringComparison.Ordinal) ?? false))));

        // the DTO of the account as the API hands it out
        var dto = System.Text.Json.JsonSerializer.Serialize(await app.AsAsync(AccountKit.Administrator, sp => sp.GetRequiredService<IAccounts>().GetAsync(account.AppId)));
        Assert.DoesNotContain(forbidden, f => dto.Contains(f, StringComparison.Ordinal));
    }

    /// <summary>The test sink: keeps the records instead of writing them.</summary>
    private sealed class KeepingSink : IAuditSink
    {
        private readonly ConcurrentQueue<AuditRecord> _records = new();

        public IReadOnlyList<AuditRecord> Records => [.. _records];

        public Task WriteAsync(DbConnection connection, DbTransaction transaction, string source, IReadOnlyList<AuditRecord> records, CancellationToken ct)
        {
            foreach (var record in records)
            {
                _records.Enqueue(record);
            }

            return Task.CompletedTask;
        }
    }
}
