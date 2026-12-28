using MatBiz.Contracts.Accounting;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;

namespace MatBiz.Accounting.Models;

/// <summary>How the company keeps its books (table <c>accounting.Books</c>, one row per company). Without a row nothing is booked.</summary>
internal sealed class Books : CompanyEntity, INotInChangeLog
{
    /// <summary>The chart the books were set up with. It stays: the numbers of the journal are those of this chart.</summary>
    public DatevChart Chart { get; set; }

    /// <summary>How many digits an account has; one of a customer or supplier has one more.</summary>
    public int AccountLength { get; set; }

    /// <summary>The first day that is booked.</summary>
    public DateOnly BookFrom { get; set; }

    /// <summary>Whether records are booked by themselves.</summary>
    public bool AutoPost { get; set; }
}

/// <summary>An account (table <c>accounting.Account</c>). What was booked on keeps its number, kind and tax for good; only its name changes.</summary>
[RecordType(AccountingNames.Account)]
internal sealed class Account : CompanyEntity, INotInChangeLog
{
    /// <summary>The longest number.</summary>
    public const int NumberLength = 10;

    /// <summary>The longest name.</summary>
    public const int NameLength = 200;

    public string Number { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public LedgerAccountType Type { get; set; }

    /// <summary>What an amount on it means for the VAT; null for nothing.</summary>
    public LedgerTaxRole? TaxRole { get; set; }

    public string? TaxCase { get; set; }

    /// <summary>The rate; null for every rate of the case.</summary>
    public decimal? TaxPercent { get; set; }

    /// <summary>It came with the chart.</summary>
    [NoAudit]
    public bool IsSystem { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>The VAT of an amount somebody books on it by hand.</summary>
    public LedgerTax? Tax => TaxRole is { } role && TaxCase is { } taxCase ? new LedgerTax(role, taxCase, TaxPercent) : null;
}

/// <summary>Which account takes a tax (table <c>accounting.PostingRule</c>). Everything else goes to the accounts of the DATEV settings: there is no second list of those.</summary>
internal sealed class PostingRule : CompanyEntity, INotInChangeLog, IAuditChild
{
    /// <summary>The longest place.</summary>
    public const int PlaceLength = 80;

    /// <summary>The place (<see cref="LedgerTax.Key"/>), once per company.</summary>
    public string Place { get; set; } = string.Empty;

    public long AccountId { get; set; }

    public Account Account { get; set; } = null!;

    public Contracts.Records.RecordRef AuditRoot => new(AccountingNames.Account, Account?.AppId ?? AppId);
}
