using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Companies;

/// <summary>A bank account of a company, table <c>kernel.CompanyBankAccount</c>: the IBAN once per company, exactly one default when there are any.</summary>
internal sealed class CompanyBankAccount : CompanyEntity
{
    public string? Label { get; set; }

    public string? BankName { get; set; }

    /// <summary>Normalized: upper case, no spaces.</summary>
    public string Iban { get; set; } = string.Empty;

    /// <summary>Normalized, or null.</summary>
    public string? Bic { get; set; }

    public string? AccountHolder { get; set; }

    public bool IsDefault { get; set; }

    public int SortOrder { get; set; }
}

/// <summary>The logo of a company, table <c>kernel.CompanyLogo</c>: one row per company (a removed logo is a deleted row that a new one takes again); its bytes never reach the audit log.</summary>
internal sealed class CompanyLogo : CompanyEntity, INotAudited
{
    public byte[] Content { get; set; } = [];

    public string ContentType { get; set; } = string.Empty;

    /// <summary>The SHA-256 of <see cref="Content"/>, lower case hex.</summary>
    public string Sha256 { get; set; } = string.Empty;

    public int? Width { get; set; }

    public int? Height { get; set; }
}

/// <summary>
/// That a person (an account, K-03; a number without a foreign key) works in a company, table <c>kernel.CompanyMember</c>. Not owned by a
/// company in the sense of the query filter: the companies of a person are read across companies; the change log files it under its company.
/// </summary>
internal sealed class CompanyMember : BizEntity
{
    public long CompanyId { get; set; }

    public long PersonId { get; set; }

    /// <summary>When the person last chose the company (UTC); the resolver takes the latest when nothing else is asked for.</summary>
    public DateTime? LastUsedDate { get; set; }

    protected internal override long? ChangeLogCompanyId => CompanyId;
}

internal sealed class CompanyBankAccountConfiguration : IEntityTypeConfiguration<CompanyBankAccount>
{
    public void Configure(EntityTypeBuilder<CompanyBankAccount> builder)
    {
        // once per company among the accounts that are not deleted
        builder.HasIndex(x => new { x.CompanyId, x.Iban }).IsUnique().HasFilter("\"UpdateState\" <> 0");
        builder.Property(x => x.Label).HasMaxLength(Company.TextLength);
        builder.Property(x => x.BankName).HasMaxLength(Company.TextLength);
        builder.Property(x => x.Iban).HasMaxLength(Domain.Companies.Iban.MaxLength);
        builder.Property(x => x.Bic).HasMaxLength(11);
        builder.Property(x => x.AccountHolder).HasMaxLength(Company.TextLength);
    }
}

internal sealed class CompanyLogoConfiguration : IEntityTypeConfiguration<CompanyLogo>
{
    public void Configure(EntityTypeBuilder<CompanyLogo> builder)
    {
        builder.HasIndex(x => x.CompanyId).IsUnique();
        builder.Property(x => x.Content).HasColumnType("bytea");
        builder.Property(x => x.ContentType).HasMaxLength(40);
        builder.Property(x => x.Sha256).HasMaxLength(64);
    }
}

internal sealed class CompanyMemberConfiguration : IEntityTypeConfiguration<CompanyMember>
{
    public void Configure(EntityTypeBuilder<CompanyMember> builder)
    {
        builder.HasIndex(x => new { x.CompanyId, x.PersonId }).IsUnique();
        builder.HasIndex(x => x.PersonId);
    }
}
