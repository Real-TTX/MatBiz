using MatBiz.Host.Accounts.Models;
using MatBiz.Host.Backup.Models;
using MatBiz.Host.Devices.Models;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Data;

/// <summary>
/// The host's own database, schema <c>host</c> (K-03): accounts, sessions, the second step, preferences and the rules of the sign-in. K-19 adds the
/// targets, plans and runs of the backup, K-16 the devices of the client API. Migrated by <c>BizMigrator</c> after the kernel; only the host's account services
/// use it, never a page.
/// </summary>
internal sealed class HostDbContext(DbContextOptions<HostDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema (without the host's prefix).</summary>
    public const string HostSchema = "host";

    public override string Schema => HostSchema;

    public DbSet<Account> Account => Set<Account>();

    public DbSet<AccountTotp> AccountTotp => Set<AccountTotp>();

    public DbSet<AccountRecoveryCode> AccountRecoveryCode => Set<AccountRecoveryCode>();

    public DbSet<AccountSession> AccountSession => Set<AccountSession>();

    public DbSet<AccountPreference> AccountPreference => Set<AccountPreference>();

    public DbSet<SecurityPolicy> SecurityPolicy => Set<SecurityPolicy>();

    public DbSet<AccountLink> AccountLink => Set<AccountLink>();

    public DbSet<BackupTarget> BackupTarget => Set<BackupTarget>();

    public DbSet<BackupPlan> BackupPlan => Set<BackupPlan>();

    public DbSet<BackupRun> BackupRun => Set<BackupRun>();

    public DbSet<DeviceCode> DeviceCode => Set<DeviceCode>();

    public DbSet<Device> Device => Set<Device>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.DisplayName).HasMaxLength(Accounts.Models.Account.NameLength);
            e.Property(x => x.PasswordHash).HasMaxLength(200);
            e.Property(x => x.Language).HasMaxLength(Accounts.Models.Account.LanguageLength);
            e.Property(x => x.TimeZone).HasMaxLength(Accounts.Models.Account.TimeZoneLength);
            e.Property(x => x.Theme).HasMaxLength(Accounts.Models.Account.ThemeLength);
            e.HasOne(x => x.Totp).WithOne(t => t.Account).HasForeignKey<AccountTotp>(t => t.AccountId).OnDelete(DeleteBehavior.Cascade);

            // C-02: the subject of MatIdentity, unique among the accounts that have one
            e.Property(x => x.IdentitySubject).HasMaxLength(Accounts.Models.Account.IdentitySubjectLength);
            e.HasIndex(x => x.IdentitySubject).IsUnique().HasFilter("\"IdentitySubject\" IS NOT NULL");
        });

        modelBuilder.Entity<AccountTotp>(e =>
        {
            e.HasIndex(x => x.AccountId).IsUnique();
            e.Property(x => x.Secret).HasMaxLength(1000);
            e.HasMany(x => x.RecoveryCodes).WithOne(r => r.AccountTotp).HasForeignKey(r => r.AccountTotpId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccountRecoveryCode>(e => e.Property(x => x.CodeHash).HasMaxLength(64));

        modelBuilder.Entity<AccountSession>(e =>
        {
            e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => x.AccountId);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.UserAgent).HasMaxLength(Accounts.Models.AccountSession.UserAgentLength);
            e.Property(x => x.IdentitySessionId).HasMaxLength(Accounts.Models.Account.IdentitySubjectLength);
            e.HasIndex(x => x.IdentitySessionId);
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AccountPreference>(e =>
        {
            e.HasIndex(x => new { x.AccountId, x.Key }).IsUnique();
            e.Property(x => x.Key).HasMaxLength(Accounts.Models.AccountPreference.KeyLength);
            e.Property(x => x.Value).HasMaxLength(Accounts.Models.AccountPreference.ValueLength);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        });

        // K-24: the links of "Forgot your password?" and of invitations; one open link per account and purpose
        modelBuilder.Entity<AccountLink>(e =>
        {
            e.Property(x => x.TokenHash).HasMaxLength(Accounts.Models.AccountLink.HashLength);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.Property(x => x.Email).HasMaxLength(254);
            e.HasIndex(x => new { x.AccountId, x.Purpose }).IsUnique().HasFilter("\"UsedAt\" IS NULL");
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        });

        // K-19: backup targets, plans and runs of the installation
        modelBuilder.Entity<BackupTarget>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(Backup.Models.BackupTarget.NameLength);
            e.Property(x => x.Path).HasMaxLength(Backup.Models.BackupTarget.PathLength);
            e.Property(x => x.Host).HasMaxLength(Backup.Models.BackupTarget.HostLength);
            e.Property(x => x.Share).HasMaxLength(Backup.Models.BackupTarget.NameLength);
            e.Property(x => x.Domain).HasMaxLength(Backup.Models.BackupTarget.NameLength);
            e.Property(x => x.UserName).HasMaxLength(Backup.Models.BackupTarget.NameLength);
            e.Property(x => x.PasswordProtected).HasMaxLength(4000);
        });

        modelBuilder.Entity<BackupPlan>(e =>
        {
            e.Ignore(x => x.Timing);
            e.Property(x => x.Name).HasMaxLength(Backup.Models.BackupTarget.NameLength);
            e.Property(x => x.PassphraseProtected).HasMaxLength(4000);
            e.HasOne(x => x.Target).WithMany().HasForeignKey(x => x.TargetId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BackupRun>(e =>
        {
            e.HasIndex(x => x.StartedAt);
            e.Property(x => x.PlanName).HasMaxLength(Backup.Models.BackupTarget.NameLength);
            e.Property(x => x.TargetName).HasMaxLength(Backup.Models.BackupTarget.NameLength);
            e.Property(x => x.FileName).HasMaxLength(Backup.Models.BackupTarget.PathLength);
            e.Property(x => x.Message).HasMaxLength(Backup.Models.BackupRun.MessageLength);
        });

        // K-16: the devices of the client API and their sign-ins
        modelBuilder.Entity<DeviceCode>(e =>
        {
            e.HasIndex(x => x.DeviceCodeHash).IsUnique();
            e.HasIndex(x => x.UserCode);
            e.Property(x => x.DeviceCodeHash).HasMaxLength(64);
            e.Property(x => x.UserCode).HasMaxLength(Devices.Models.DeviceCode.UserCodeLength);
            e.Property(x => x.Client).HasMaxLength(Devices.Models.Device.ClientLength);
            e.Property(x => x.DeviceName).HasMaxLength(Devices.Models.Device.NameLength);
            e.Property(x => x.Platform).HasMaxLength(Devices.Models.Device.PlatformLength);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Device>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.AccountId, x.Client, x.DeviceName }).IsUnique();
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.Client).HasMaxLength(Devices.Models.Device.ClientLength);
            e.Property(x => x.DeviceName).HasMaxLength(Devices.Models.Device.NameLength);
            e.Property(x => x.Platform).HasMaxLength(Devices.Models.Device.PlatformLength);
            e.Property(x => x.LastIpAddress).HasMaxLength(64);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/MatBiz --startup-project src/MatBiz --output-dir Data/Migrations</c>.</summary>
internal sealed class HostDesignTimeFactory : BizDesignTimeFactory<HostDbContext>;
