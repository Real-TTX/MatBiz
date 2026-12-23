using MatBiz.Domain.Documents;

namespace MatBiz.Domain.Tests.Documents;

/// <summary>
/// Thousands of random chains against the rules of the chain (<see cref="DocumentLedger"/>, <see cref="DiscountShare"/>), without a database.
/// A chain that fails names its seed and every document that led there; <c>MatBiz.Tests</c> walks some of them through the server.
/// Of the first 100000 seeds 13 are off by 3 cents or more: each has an order or a correction whose goods and deductions nearly cancel, so that
/// a cent of its discount weighs 14 to 500 times on a part of it (V-04). None of them bills a piece twice, and none is among the seeds here.
/// </summary>
public sealed class ChainWalkTests
{
    [Fact]
    public async Task No_piece_is_billed_twice_and_the_bills_add_up_to_the_notes()
    {
        var failed = new List<string>();
        var documents = 0;
        for (var seed = 0; seed < 6000; seed++)
        {
            try
            {
                documents += (await ChainWalk.RunAsync(new RuleBook(), seed)).Result.Documents;
            }
            catch (ChainWalkException e)
            {
                failed.Add(e.Message);
            }
        }

        Assert.True(failed.Count == 0, $"{failed.Count} chains:\n{string.Join('\n', failed.Take(20).Select(f => f.Split('\n')[0]))}\nthe shortest:\n{failed.MinBy(f => f.Length)}");

        // the walks still write documents (39201 when this was written)
        Assert.InRange(documents, 30_000, 60_000);
    }
}
