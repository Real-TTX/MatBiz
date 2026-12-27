using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MatBiz.Domain.Tax.Reporting;

/// <summary>
/// The digest of a closed month (S-03): over the digest of the month before, the hash of every document of the month in the order of the issue, their count and sums. Whoever changes a document, takes one
/// out or puts one in changes the digest of its month, and with it that of every month after. It is worked out while the documents pass by, so a month of any size needs the same memory.
/// </summary>
public sealed class PeriodDigest : IDisposable
{
    /// <summary>The version of the form the digest is worked out over; another form gets another number, so an old digest can still be worked out.</summary>
    private const string Version = "matbiz.period.1";

    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    /// <summary>Begins the digest of a month.</summary>
    /// <param name="company">The company.</param>
    /// <param name="year">The year.</param>
    /// <param name="month">The month.</param>
    /// <param name="previous">The digest of the month before; empty for the first one.</param>
    public PeriodDigest(Guid company, int year, int month, string previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        Line(Version, company.ToString("D"), year.ToString("0000", CultureInfo.InvariantCulture) + "-" + month.ToString("00", CultureInfo.InvariantCulture), previous);
    }

    /// <summary>How many documents were added.</summary>
    public int Documents { get; private set; }

    /// <summary>The next document in the order of the issue, with the hash of its content.</summary>
    public void Add(Guid document, string hash)
    {
        ArgumentNullException.ThrowIfNull(hash);
        Documents++;
        Line(document.ToString("D"), hash);
    }

    /// <summary>The digest (lower case hex) with the sums of the month; nothing can be added after it.</summary>
    public string Finish(string currency, decimal net, decimal tax, decimal gross, int otherCurrency)
    {
        Line(
            "sum", Documents.ToString(CultureInfo.InvariantCulture), currency, net.ToString("0.00", CultureInfo.InvariantCulture), tax.ToString("0.00", CultureInfo.InvariantCulture),
            gross.ToString("0.00", CultureInfo.InvariantCulture), otherCurrency.ToString(CultureInfo.InvariantCulture));
        return Convert.ToHexStringLower(_hash.GetHashAndReset());
    }

    public void Dispose() => _hash.Dispose();

    private void Line(params string[] parts) => _hash.AppendData(Encoding.UTF8.GetBytes(string.Join('|', parts) + "\n"));
}
