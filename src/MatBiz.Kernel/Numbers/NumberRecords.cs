using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MatBiz.Kernel.Numbers;

/// <summary>
/// The pattern a company chose for a number range, table <c>kernel.NumberRange</c>: one row per company and range while it has one of its own
/// (a reset is a deleted row; without a row the range's <see cref="NumberRangeDefinition.DefaultPattern"/> holds). Its changes are audited.
/// </summary>
internal sealed class NumberRange : CompanyEntity
{
    public const int KeyLength = 100;

    public const int PatternLength = 40;

    /// <summary>The key of the range (<c>invoicing.invoice</c>).</summary>
    public string RangeKey { get; set; } = string.Empty;

    /// <summary>The pattern (<c>RE-{YYYY}-{NNNN}</c>), checked with <c>NumberPattern.Problem</c>.</summary>
    public string Pattern { get; set; } = string.Empty;
}

/// <summary>
/// The counter of a range in a period, table <c>kernel.NumberSequence</c>: a plain counter without <see cref="BizEntity"/> (no <c>AppId</c>,
/// no revision, no audit, no change log), written only with raw SQL in the transaction of whoever takes a number (<see cref="NumberService"/>).
/// </summary>
internal sealed class NumberSequence
{
    public const int PeriodLength = 7;

    public long CompanyId { get; set; }

    /// <summary>The key of the range.</summary>
    public string RangeKey { get; set; } = string.Empty;

    /// <summary>The period the counter counts in: <c>2026</c>, <c>2026-10</c> or empty (<c>NumberPattern.PeriodKey</c>).</summary>
    public string Period { get; set; } = string.Empty;

    /// <summary>The last counter given out.</summary>
    public long LastValue { get; set; }

    /// <summary>When the counter last moved (UTC).</summary>
    public DateTime UpdateDate { get; set; }
}

internal sealed class NumberRangeConfiguration : IEntityTypeConfiguration<NumberRange>
{
    public void Configure(EntityTypeBuilder<NumberRange> builder)
    {
        // once per company among the rows that are not deleted: a reset deletes the row, the next own pattern adds a new one
        builder.HasIndex(x => new { x.CompanyId, x.RangeKey }).IsUnique().HasFilter("\"UpdateState\" <> 0");
        builder.Property(x => x.RangeKey).HasMaxLength(NumberRange.KeyLength);
        builder.Property(x => x.Pattern).HasMaxLength(NumberRange.PatternLength);
    }
}

internal sealed class NumberSequenceConfiguration : IEntityTypeConfiguration<NumberSequence>
{
    public void Configure(EntityTypeBuilder<NumberSequence> builder)
    {
        // the key is the target of INSERT … ON CONFLICT: one row per company, range and period
        builder.HasKey(x => new { x.CompanyId, x.RangeKey, x.Period });
        builder.Property(x => x.RangeKey).HasMaxLength(NumberRange.KeyLength);
        builder.Property(x => x.Period).HasMaxLength(NumberSequence.PeriodLength);
    }
}
