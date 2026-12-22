using MatBiz.Contacts.Models;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Contacts.Data;

/// <summary>The database of the module contacts, schema <c>contacts</c>: contacts, their further addresses, the links of persons to companies and the history.</summary>
internal sealed class ContactsDbContext(DbContextOptions<ContactsDbContext> options, BizDbDependencies deps) : BizDbContext(options, deps)
{
    /// <summary>The schema and the id of the module.</summary>
    public const string SchemaName = "contacts";

    public override string Schema => SchemaName;

    public DbSet<Contact> Contact => Set<Contact>();

    public DbSet<ContactAddress> ContactAddress => Set<ContactAddress>();

    public DbSet<ContactLink> ContactLink => Set<ContactLink>();

    public DbSet<ContactNote> ContactNote => Set<ContactNote>();

    protected override void OnModuleModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Contact>(e =>
        {
            // a number once per company, also among deleted contacts (their numbers stand on old documents)
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Name });
            e.HasIndex(x => new { x.CompanyId, x.VatId });
            e.Property(x => x.Number).HasMaxLength(Models.Contact.NumberLength);
            e.Property(x => x.Name).HasMaxLength(Models.Contact.NameLength);
            e.Property(x => x.Addition).HasMaxLength(Models.Contact.TextLength);
            e.Property(x => x.Salutation).HasMaxLength(Models.Contact.ShortLength);
            e.Property(x => x.Title).HasMaxLength(Models.Contact.ShortLength);
            e.Property(x => x.FirstName).HasMaxLength(100);
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.Email).HasMaxLength(Models.Contact.TextLength);
            e.Property(x => x.Phone).HasMaxLength(Models.Contact.ShortLength);
            e.Property(x => x.Mobile).HasMaxLength(Models.Contact.ShortLength);
            e.Property(x => x.Website).HasMaxLength(300);
            e.Property(x => x.Street).HasMaxLength(Models.Contact.TextLength);
            e.Property(x => x.PostalCode).HasMaxLength(20);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.Country).HasMaxLength(2);
            e.Property(x => x.Language).HasMaxLength(10);
            e.Property(x => x.VatId).HasMaxLength(30);
            e.Property(x => x.TaxNumber).HasMaxLength(30);
            e.Property(x => x.BuyerReference).HasMaxLength(Models.Contact.ShortLength);
            e.Property(x => x.InvoiceEmail).HasMaxLength(Models.Contact.TextLength);
            e.Property(x => x.Iban).HasMaxLength(34);
            e.Property(x => x.Bic).HasMaxLength(11);
            e.Property(x => x.TaxCase).HasMaxLength(Models.Contact.ShortLength);
            e.Property(x => x.PriceGroup).HasMaxLength(Models.Contact.ShortLength);
            e.Property(x => x.Industry).HasMaxLength(Models.Contact.ShortLength);
            e.Property(x => x.Group).HasMaxLength(Models.Contact.ShortLength);
            e.Property(x => x.Source).HasMaxLength(Models.Contact.ShortLength);
            e.Property(x => x.Remarks).HasMaxLength(Models.Contact.RemarksLength);
            e.HasOne<Contact>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.HasCustomValues();
        });
        modelBuilder.Entity<ContactAddress>(e =>
        {
            e.HasIndex(x => new { x.ContactId, x.Kind });
            e.Property(x => x.Name).HasMaxLength(Models.Contact.TextLength);
            e.Property(x => x.Addition).HasMaxLength(Models.Contact.TextLength);
            e.Property(x => x.Street).HasMaxLength(Models.Contact.TextLength);
            e.Property(x => x.PostalCode).HasMaxLength(20);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.Country).HasMaxLength(2);
            e.HasOne(x => x.Contact).WithMany(x => x.Addresses).HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ContactLink>(e =>
        {
            // a person once per company among the links that are there (a link ended softly may come again)
            e.HasIndex(x => new { x.PersonId, x.OrganizationId }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => x.OrganizationId);
            e.Property(x => x.Position).HasMaxLength(100);
            e.Property(x => x.Department).HasMaxLength(100);
            e.Property(x => x.Email).HasMaxLength(Models.Contact.TextLength);
            e.Property(x => x.Phone).HasMaxLength(Models.Contact.ShortLength);
            e.HasOne(x => x.Person).WithMany().HasForeignKey(x => x.PersonId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ContactNote>(e =>
        {
            e.HasIndex(x => new { x.ContactId, x.OccurredAt });
            e.Property(x => x.Text).HasMaxLength(Models.ContactNote.TextLength);
            e.HasOne(x => x.Contact).WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

/// <summary>
/// For <c>dotnet ef</c>: <c>dotnet ef migrations add &lt;Name&gt; --project src/Modules/MatBiz.Contacts --startup-project src/Modules/MatBiz.Contacts
/// --output-dir Data/Migrations</c>.
/// </summary>
internal sealed class ContactsDesignTimeFactory : BizDesignTimeFactory<ContactsDbContext>;
