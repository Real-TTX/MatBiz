using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Data;
using MatBiz.Subscriptions.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Subscriptions.Data;

/// <summary>The database of the module, schema <c>subscriptions</c>: the templates, their lines and their runs.</summary>
internal sealed class SubscriptionsDbContext(DbContextOptions<SubscriptionsDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "subscriptions";

    /// <summary>The index that lets a date of a subscription have one invoice.</summary>
    public const string CreatedIndex = "IX_SubscriptionRun_Created";

    public override string Schema => SchemaName;

    public DbSet<Subscription> Subscription => Set<Subscription>();

    public DbSet<SubscriptionLine> SubscriptionLine => Set<SubscriptionLine>();

    public DbSet<SubscriptionRun> SubscriptionRun => Set<SubscriptionRun>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Subscription>(e =>
        {
            // what the scheduler looks for every minute
            e.HasIndex(x => new { x.CompanyId, x.NextRunDate }).HasFilter("\"NextRunDate\" IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.ContactAppId });
            e.Property(x => x.Name).HasMaxLength(Models.Subscription.NameLength);
            e.Property(x => x.Title).HasMaxLength(Models.Subscription.TitleLength);
            e.Property(x => x.IntroText).HasMaxLength(Models.Subscription.TextLength);
            e.Property(x => x.ClosingText).HasMaxLength(Models.Subscription.TextLength);
            e.Property(x => x.ContractNumber).HasMaxLength(Models.Subscription.ContractNumberLength);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.TaxCase).HasMaxLength(Models.SubscriptionLine.KeyLength);
            e.Property(x => x.ExemptionReason).HasMaxLength(1000);
            e.Property(x => x.DiscountLabel).HasMaxLength(Models.Subscription.TitleLength);
            e.Property(x => x.LastError).HasMaxLength(Models.Subscription.MessageLength);
            e.Property(x => x.CashDiscountPercent).HasColumnType("numeric(9,4)");
            e.Property(x => x.DiscountPercent).HasColumnType("numeric(9,4)");
        });
        modelBuilder.Entity<SubscriptionLine>(e =>
        {
            e.HasOne(x => x.Subscription).WithMany(x => x.Lines).HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.ClientCascade);
            e.HasIndex(x => new { x.SubscriptionId, x.Position });
            e.Property(x => x.Name).HasMaxLength(Models.SubscriptionLine.NameLength);
            e.Property(x => x.Description).HasMaxLength(Models.Subscription.TextLength);
            e.Property(x => x.ItemNumber).HasMaxLength(Models.SubscriptionLine.NumberLength);
            e.Property(x => x.Unit).HasMaxLength(Models.SubscriptionLine.UnitLength);
            e.Property(x => x.TaxCase).HasMaxLength(Models.SubscriptionLine.KeyLength);
            e.Property(x => x.RateClass).HasMaxLength(Models.SubscriptionLine.KeyLength);
            e.Property(x => x.Quantity).HasColumnType("numeric(18,3)");
            e.Property(x => x.UnitPrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.DiscountPercent).HasColumnType("numeric(9,4)");
        });
        modelBuilder.Entity<SubscriptionRun>(e =>
        {
            e.HasOne(x => x.Subscription).WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Restrict);

            // one invoice per subscription and date
            e.HasIndex(x => new { x.SubscriptionId, x.ScheduledDate }).IsUnique().HasDatabaseName(CreatedIndex).HasFilter($"\"Status\" = '{nameof(SubscriptionRunStatus.Created)}'");
            e.HasIndex(x => new { x.SubscriptionId, x.RunDate });
            e.HasIndex(x => new { x.CompanyId, x.MailState }).HasFilter($"\"MailState\" = '{nameof(SubscriptionMailState.Pending)}'");
            e.Property(x => x.DocumentNumber).HasMaxLength(Models.SubscriptionRun.NumberLength);
            e.Property(x => x.Message).HasMaxLength(Models.Subscription.MessageLength);
            e.Property(x => x.MailError).HasMaxLength(Models.Subscription.MessageLength);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Subscriptions --startup-project src/Modules/MatBiz.Subscriptions
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class SubscriptionsDesignTimeFactory : BizDesignTimeFactory<SubscriptionsDbContext>;
