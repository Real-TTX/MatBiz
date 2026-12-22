using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Companies;

/// <summary>
/// A company (the tenant) and its master data, table <c>kernel.Company</c>. It belongs to no company itself, but the change log files its
/// changes under its own id, so a client of the company sees them. A company is never deleted, only taken out of use (<see cref="IsActive"/>).
/// </summary>
internal sealed class Company : BizEntity, ISoftDeletable
{
    public const int NameLength = 200;
    public const int TextLength = 200;
    public const int ShortLength = 40;

    public string Name { get; set; } = string.Empty;

    public string? NameLine2 { get; set; }

    public string Slug { get; set; } = string.Empty;

    public string? Manager { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string Country { get; set; } = CompanyDefaults.Country;

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public string? Website { get; set; }

    public string? ContactName { get; set; }

    public string? ContactPhone { get; set; }

    public string? ContactEmail { get; set; }

    public string? TaxNumber { get; set; }

    public string? VatId { get; set; }

    public string? Register { get; set; }

    public bool SmallBusiness { get; set; }

    public string Currency { get; set; } = CompanyDefaults.Currency;

    public string Language { get; set; } = CompanyDefaults.Language;

    public string TimeZone { get; set; } = CompanyDefaults.TimeZone;

    public bool IsActive { get; set; } = true;

    public UpdateState UpdateState { get; set; } = UpdateState.Created;

    protected internal override long? ChangeLogCompanyId => Id;
}

/// <summary>The defaults of a new company.</summary>
public static class CompanyDefaults
{
    /// <summary>Germany.</summary>
    public const string Country = "DE";

    /// <summary>Euro.</summary>
    public const string Currency = "EUR";

    /// <summary>German.</summary>
    public const string Language = "de";

    /// <summary>Berlin.</summary>
    public const string TimeZone = "Europe/Berlin";
}

internal sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(EntityTypeBuilder<Company> builder)
    {
        builder.HasIndex(x => x.Slug).IsUnique();
        builder.Property(x => x.Name).HasMaxLength(Company.NameLength);
        builder.Property(x => x.NameLine2).HasMaxLength(Company.TextLength);
        builder.Property(x => x.Slug).HasMaxLength(Domain.Companies.Slug.MaxLength);
        builder.Property(x => x.Manager).HasMaxLength(Company.TextLength);
        builder.Property(x => x.Street).HasMaxLength(Company.TextLength);
        builder.Property(x => x.PostalCode).HasMaxLength(Company.ShortLength);
        builder.Property(x => x.City).HasMaxLength(Company.TextLength);
        builder.Property(x => x.Country).HasMaxLength(2);
        builder.Property(x => x.Email).HasMaxLength(Company.TextLength);
        builder.Property(x => x.Phone).HasMaxLength(Company.ShortLength);
        builder.Property(x => x.Website).HasMaxLength(Company.TextLength);
        builder.Property(x => x.ContactName).HasMaxLength(Company.TextLength);
        builder.Property(x => x.ContactPhone).HasMaxLength(Company.ShortLength);
        builder.Property(x => x.ContactEmail).HasMaxLength(Company.TextLength);
        builder.Property(x => x.TaxNumber).HasMaxLength(Company.ShortLength);
        builder.Property(x => x.VatId).HasMaxLength(Company.ShortLength);
        builder.Property(x => x.Register).HasMaxLength(Company.TextLength);
        builder.Property(x => x.Currency).HasMaxLength(3);
        builder.Property(x => x.Language).HasMaxLength(10);
        builder.Property(x => x.TimeZone).HasMaxLength(64);
    }
}
