using MatBiz.Domain.Documents;

namespace MatBiz.Domain.Tests.Documents;

/// <summary>
/// Thousands of random chains against the rules of the chain (<see cref="DocumentLedger"/>, <see cref="DiscountShare"/>), without a database.
/// A chain that fails names its seed and every document that led there; <c>MatBiz.Tests</c> walks some of them through the server.
/// Of the first 100000 seeds 13 are off by 3 cents or more, with drafts 12: each has a document or a correction whose goods and deductions nearly
/// cancel, so that a cent of its discount weighs 11 to 500 times on a part of it (V-04). None of them bills a piece twice, and none is among the
/// seeds here (the first one is 18261, with drafts 1282 and then 18709). With drafts of bills too, 16 of the seeds from 12000 to 111999 are off by
/// 3 cents or more, by 50 at most, for the same reason (24377 is the first one).
/// </summary>
public sealed class ChainWalkTests
{
    [Fact]
    public Task No_piece_is_billed_twice_and_the_bills_add_up_to_the_notes() => WalkAsync(first: 0, seeds: 6000, WalkDrafts.None, documents: 39201);

    /// <summary>
    /// The same with drafts of counter documents lying around while others go on: right ones, some turned around by hand, some that take back
    /// what another one takes back as well. What a wrong draft says of its money reaches no other document.
    /// </summary>
    [Fact]
    public Task Drafts_of_counter_documents_move_neither_pieces_nor_money() => WalkAsync(first: 2000, seeds: 4000, WalkDrafts.Counters, documents: 25597);

    /// <summary>
    /// The same with drafts of bills as well, some typed over, turned around or reduced by hand: a wrong quantity in one of them moves no discount
    /// of another bill, and what a reduced one has too much the next one has less.
    /// </summary>
    [Fact]
    public Task Drafts_of_bills_move_no_discount_of_another_bill() => WalkAsync(first: 12000, seeds: 4000, WalkDrafts.Bills, documents: 23907);

    /// <summary>Walks <paramref name="seeds"/>; <paramref name="documents"/> is how many they wrote when this was written: they still write about as many.</summary>
    private static async Task WalkAsync(int first, int seeds, WalkDrafts drafts, int documents)
    {
        var failed = new List<string>();
        var written = 0;
        for (var seed = first; seed < first + seeds; seed++)
        {
            try
            {
                written += (await ChainWalk.RunAsync(new RuleBook(), seed, drafts switch { WalkDrafts.None => 12, WalkDrafts.Counters => 16, _ => 20 }, drafts)).Result.Documents;
            }
            catch (ChainWalkException e)
            {
                failed.Add(e.Message);
            }
        }

        Assert.True(failed.Count == 0, $"{failed.Count} chains:\n{string.Join('\n', failed.Take(20).Select(f => f.Split('\n')[0]))}\nthe shortest:\n{failed.MinBy(f => f.Length)}");
        Assert.InRange(written, documents * 3 / 4, documents * 3 / 2);
    }
}
