using MatBiz.Contracts.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tests.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Documents;

/// <summary>
/// The random chains of <c>MatBiz.Domain.Tests</c> through the server and its database: it writes the documents the rules ask for, quantity by
/// quantity and cent by cent. Thousands of chains run there, without a database; these few show that the service hands the rules what they need.
/// </summary>
[Collection(DocumentsCollection.Name)]
public sealed class ChainWalkServerTests(DocumentsFactory app)
{
    [DatabaseFact]
    public async Task The_server_writes_the_documents_the_rules_ask_for()
    {
        foreach (var seed in Enumerable.Range(0, 14))
        {
            var drafts = seed >= 8;
            var rules = await ChainWalk.RunAsync(new RuleBook(), seed, drafts: drafts);
            var server = await ChainWalk.RunAsync(new ServerBook(app, await app.CompanyAsync()), seed, drafts: drafts);
            Assert.Equal(rules.Log, server.Log);
        }
    }

    private sealed class ServerBook(DocumentsFactory app, long company) : IChainBook
    {
        public Task<WalkDocument> NoteAsync(IReadOnlyList<WalkPosition> positions, decimal? discountPercent, decimal? discountAmount) =>
            IssueAsync(d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input() with
            {
                DiscountPercent = discountPercent,
                DiscountAmount = discountAmount,
                Lines =
                [
                    .. positions.Select(p => new DocumentLineInput
                    {
                        Name = "Position",
                        Quantity = p.Quantity,
                        UnitPrice = p.Price,
                        DiscountPercent = p.DiscountPercent,
                        RateClass = p.Reduced ? TaxRateClasses.Reduced : TaxRateClasses.Standard,
                    }),
                ],
            }));

        public async Task<IReadOnlyList<decimal>> OpenAsync(WalkDocument document, string type) =>
            [.. (await app.DocsAsync(company, d => d.OpenQuantitiesAsync(document.Id, type))).Select(l => l.Open)];

        public Task<WalkDocument> SuccessorAsync(string type, IReadOnlyList<WalkDocument> sources, IReadOnlyDictionary<Guid, decimal>? quantities) =>
            IssueAsync(d => d.CreateSuccessorAsync(new SuccessorInput(type, [.. sources.Select(s => s.Id)], quantities is null ? null : [.. quantities.Select(q => new SuccessorLineInput(q.Key, q.Value))])));

        public Task<WalkDocument> CounterAsync(WalkDocument original, IReadOnlyDictionary<Guid, decimal>? quantities) =>
            IssueAsync(d => d.CreateCounterAsync(original.Id, new CounterInput(quantities is null ? null : [.. quantities.Select(q => new CounterLineInput(q.Key, q.Value))])));

        public async Task<WalkDocument> CounterDraftAsync(WalkDocument original, IReadOnlyDictionary<Guid, decimal>? quantities, IReadOnlyDictionary<Guid, decimal>? byHand)
        {
            var draft = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput(quantities is null ? null : [.. quantities.Select(q => new CounterLineInput(q.Key, q.Value))])));
            return Written(byHand is null ? draft : await app.DocsAsync(company, d => d.UpdateAsync(draft.Id, DocumentsFactory.Input() with
            {
                Lines = [.. draft.Lines.Select(l => new DocumentLineInput { Id = l.Id, Name = l.Name, Quantity = -byHand.GetValueOrDefault(l.SourceLineId!.Value, -l.Quantity) })],
            }, draft.Revision)));
        }

        public async Task<WalkDocument> IssueAsync(WalkDocument draft) => Written(await app.DocsAsync(company, d => d.TransitionAsync(draft.Id, "issue", null)));

        public Task DeleteAsync(WalkDocument draft) => app.DocsAsync(company, async d =>
        {
            await d.DeleteDraftAsync(draft.Id, null);
            return true;
        });

        public Task WithdrawAsync(WalkDocument note) => app.DocsAsync(company, d => d.TransitionAsync(note.Id, "withdraw", null, "Kunde sagt ab"));

        private async Task<WalkDocument> IssueAsync(Func<IDocuments, Task<DocumentDto>> make)
        {
            var draft = await app.DocsAsync(company, make);
            Assert.Empty(draft.Problems);
            return Written(await app.IssueAsync(company, draft));
        }

        private static WalkDocument Written(DocumentDto document) => new(
            document.Id, document.TypeId, [.. document.Lines.Select(l => new WalkLine(l.Id, l.SourceLineId, l.Quantity))], document.DiscountAmount, document.Totals.Net, document.Totals.Tax);
    }
}
