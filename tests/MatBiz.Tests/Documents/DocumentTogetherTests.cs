using MatBiz.Contracts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Documents;

/// <summary><see cref="IDocuments.TogetherAsync"/> (E-04): a document made and issued in one transaction with what a module writes, or not at all.</summary>
[Collection(InvoicingCollection.Name)]
public sealed class DocumentTogetherTests(InvoicingFactory app)
{
    [DatabaseFact]
    public async Task What_is_made_together_is_there_together_or_not_at_all()
    {
        var company = await app.CompanyAsync("Zusammen");
        var admin = TestActors.Admin(company);
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin), Line("Kabel", 1m, 100m));

        // it breaks after the issue: no draft, no number, no event
        await Assert.ThrowsAsync<InvalidOperationException>(() => TogetherAsync<int>((documents, _) => throw new InvalidOperationException("Something of the module failed.")));
        Assert.Equal(0, await CountAsync());
        Assert.Empty(await app.EventsAsync(company));

        // a step inside is refused and somebody goes on: half of it does not stay
        await Assert.ThrowsAsync<InvalidOperationException>(() => TogetherAsync(async (documents, issued) =>
        {
            Assert.NotNull(await CodeAsync(() => documents.TransitionAsync(issued.Id, "gibt.es.nicht", issued.Revision)));
            return 0;
        }));
        Assert.Equal(0, await CountAsync());

        // together: both documents, the first two numbers, and the same service goes on as always
        await app.AsAsync(admin, async sp =>
        {
            var documents = sp.GetRequiredService<IDocuments>();
            var second = await documents.TogetherAsync(async (work, ct) =>
            {
                Assert.Same(work.Connection, work.Transaction.Connection);
                await IssuedAsync(documents, ct);
                return await IssuedAsync(documents, ct);
            });
            Assert.EndsWith("0002", second.Number, StringComparison.Ordinal);
            Assert.Equal(DocumentPhase.Issued, (await documents.GetAsync(second.Id))!.Phase);
            Assert.EndsWith("0003", (await IssuedAsync(documents, default)).Number, StringComparison.Ordinal);
        });
        Assert.Equal(3, await CountAsync());
        Assert.Equal(3, (await app.EventsAsync(company)).Count(e => e.Type == "invoicing.invoice.issued"));

        Task<T> TogetherAsync<T>(Func<IDocuments, Contracts.Documents.DocumentDto, Task<T>> then) => app.DocsAsync(admin, documents => documents.TogetherAsync(
            async (_, ct) => await then(documents, await IssuedAsync(documents, ct))));

        async Task<Contracts.Documents.DocumentDto> IssuedAsync(IDocuments documents, CancellationToken ct)
        {
            var draft = await documents.CreateAsync(InvoicingDocuments.Invoice, input, ct);
            return await documents.TransitionAsync(draft.Id, InvoiceActions.Issue, draft.Revision, ct: ct);
        }

        async Task<int> CountAsync() => (await app.DocsAsync(admin, d => d.ListAsync(new Contracts.Documents.DocumentQuery(InvoicingDocuments.Invoice)))).Total;
    }

    [DatabaseFact]
    public async Task A_successor_and_its_change_belong_to_the_transaction_around_them()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var order = await app.OrderAsync(admin, null, InvoicingFactory.Line("Putz", 10m, 20m));
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.DocsAsync(admin, documents => documents.TogetherAsync<int>(async (_, ct) =>
        {
            var draft = await documents.CreateSuccessorAsync(new Contracts.Documents.SuccessorInput(InvoicingDocuments.Invoice, [order.Id]), ct);
            var changed = await documents.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Subject = "Anders" }, draft.Revision, ct);
            Assert.Equal(("Anders", 10m), (changed.Subject, (await documents.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice, ct))[0].Drafted));
            throw new InvalidOperationException("Something after it fails.");
        })));

        // nothing of it is left: no draft, and the order is as open as before
        Assert.Equal(0, (await app.DocsAsync(admin, d => d.ListAsync(new Contracts.Documents.DocumentQuery(InvoicingDocuments.Invoice)))).Total);
        Assert.Equal((0m, 10m), (await app.DocsAsync(admin, d => d.OpenQuantitiesAsync(order.Id, InvoicingDocuments.Invoice))).Select(q => (q.Drafted, q.Open)).Single());
    }
}
