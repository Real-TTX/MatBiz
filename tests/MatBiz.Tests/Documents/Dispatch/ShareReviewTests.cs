using System.Net;
using System.Text.RegularExpressions;
using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Rendering;
using MatBiz.Sales;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Documents.Dispatch;

/// <summary>What the review of the links found (V-11): what a stranger may cost, and that a link shows nobody in the company more than MatBiz does.</summary>
[Collection(DispatchCollection.Name)]
public sealed partial class ShareReviewTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task A_long_document_shows_its_first_pages_and_says_where_the_rest_is()
    {
        Assert.InRange(DocumentShareService.SharedPages, 1, IDocumentOutput.MaxPreviewPages);
        await app.SetPublicUrlAsync();
        var admin = TestActors.Admin(await app.CompanyAsync());
        var text = string.Join('\n', Enumerable.Range(1, 14).Select(i => "Zeile " + i));
        var invoice = await app.InvoiceForMailAsync(admin, DispatchKit.Address(), d => d with { Lines = [.. Enumerable.Range(1, 45).Select(i => Line("Lautsprecher " + i, 1m, 10m) with { Description = text })] });
        var pages = (await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentOutput>().PreviewAsync(invoice.Id))).PageCount;
        Assert.True(pages > DocumentShareService.SharedPages, $"{pages} pages");

        var link = PathOf(await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput())));
        using var reader = app.NewClient();
        var page = await reader.GetStringAsync(new Uri(link, UriKind.Relative));
        Assert.Equal(DocumentShareService.SharedPages, PictureRegex().Count(page));
        Assert.All(PictureRegex().Matches(page), m => Assert.Contains("width=\"1075\" height=\"1520\"", m.Value, StringComparison.Ordinal));
        Assert.Contains($"Alle {pages} Seiten stehen im PDF.", WebUtility.HtmlDecode(page), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(reader, link + "?handler=Page&page=" + DocumentShareService.SharedPages));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(reader, link + "?handler=Page&page=" + (DocumentShareService.SharedPages + 1)));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(reader, link + "?handler=Page&page=0"));

        // a short one says nothing about it
        var shorter = await app.InvoiceForMailAsync(admin, DispatchKit.Address());
        page = await reader.GetStringAsync(new Uri(PathOf(await app.SharesAsync(admin, s => s.CreateAsync(shorter.Id, new ShareInput()))), UriKind.Relative));
        Assert.Single(PictureRegex().Matches(page));
        Assert.DoesNotContain("data-shared-rest", page, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_issued_document_is_drawn_once_and_the_link_is_checked_before_every_picture()
    {
        await app.SetPublicUrlAsync();
        var admin = TestActors.Admin(await app.CompanyAsync());
        var invoice = await app.InvoiceForMailAsync(admin, DispatchKit.Address());
        var open = await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput()));
        var closed = PathOf(await app.SharesAsync(admin, s => s.CreateAsync(invoice.Id, new ShareInput(Password: "elbe-2026"))));
        using var reader = app.NewClient();
        var first = await reader.GetByteArrayAsync(new Uri(PathOf(open) + "?handler=Page&page=1", UriKind.Relative));

        // whoever draws once more finds nothing to draw from: what comes now is what was drawn before
        Assert.Equal(1, await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlAsync(
            $"""UPDATE kernel."DocumentArtifact" SET "Content" = '\x00'::bytea WHERE "DocumentAppId" = {invoice.Id} AND "Kind" = {nameof(DocumentArtifactKind.PrintModel)}""")));
        Assert.Equal(first, await reader.GetByteArrayAsync(new Uri(PathOf(open) + "?handler=Page&page=1", UriKind.Relative)));
        Assert.Contains("data-shared-page=\"1\"", await reader.GetStringAsync(new Uri(PathOf(open), UriKind.Relative)), StringComparison.Ordinal);

        // the pictures are there, but not for who has no password, nor for a link that ended
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(reader, closed + "?handler=Page&page=1"));
        using (var opened = await reader.PostFormAsync(closed, new Dictionary<string, string> { ["Password"] = "elbe-2026" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
        }

        Assert.Equal(first, await reader.GetByteArrayAsync(new Uri(closed + "?handler=Page&page=1", UriKind.Relative)));
        await app.SharesAsync(admin, s => s.RevokeAsync(open.Id));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(reader, PathOf(open) + "?handler=Page&page=1"));
        await app.CancelAsync(admin, invoice.Id);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(reader, closed + "?handler=Page&page=1"));
    }

    [Fact]
    public async Task Each_paper_is_drawn_once_and_only_two_at_a_time()
    {
        using var pictures = new SharedPictures();
        var go = new TaskCompletionSource();
        var (draws, running, most) = (0, 0, 0);
        var counting = new Lock();
        async Task<PageImages> DrawAsync(CancellationToken ct)
        {
            lock (counting)
            {
                draws++;
                running++;
                most = Math.Max(most, running);
            }

            await go.Task;
            lock (counting)
            {
                running--;
            }

            return new PageImages([[1]], 1);
        }

        var readers = Enumerable.Range(0, 24).Select(i => pictures.GetAsync("paper-" + (i % 6), 130, DrawAsync, CancellationToken.None)).ToList();
        go.SetResult();
        Assert.All(await Task.WhenAll(readers), p => Assert.Equal(1, p.Pages));
        Assert.Equal(6, draws);
        Assert.InRange(most, 1, SharedPictures.AtOnce);

        // another size is another drawing
        await pictures.GetAsync("paper-0", 72, DrawAsync, CancellationToken.None);
        Assert.Equal(7, draws);
    }

    [Fact]
    public async Task A_reader_who_leaves_neither_waits_nor_keeps_the_pictures_from_the_others()
    {
        using var pictures = new SharedPictures();
        using var leaves = new CancellationTokenSource();
        var draws = 0;
        var gone = pictures.GetAsync("paper", 130, async ct => { draws++; await Task.Delay(Timeout.Infinite, ct); return new PageImages([], 0); }, leaves.Token);
        using var bored = new CancellationTokenSource();
        var waiting = pictures.GetAsync("paper", 130, _ => { draws++; return Task.FromResult(new PageImages([[2]], 1)); }, bored.Token);
        var stays = pictures.GetAsync("paper", 130, _ => { draws++; return Task.FromResult(new PageImages([[3]], 1)); }, CancellationToken.None);
        Assert.Equal((1, false, false), (draws, waiting.IsCompleted, stays.IsCompleted));
        await bored.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        await leaves.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gone);
        Assert.Equal(3, (await stays).Png[0][0]);
        Assert.Equal(2, draws);
    }

    [Fact]
    public async Task The_pictures_take_no_more_room_than_they_may()
    {
        using var pictures = new SharedPictures(maxBytes: 10);
        var draws = 0;
        Task<PageImages> OfAsync(string hash, int bytes) => pictures.GetAsync(hash, 130, _ => { draws++; return Task.FromResult(new PageImages([new byte[bytes]], 1)); }, CancellationToken.None);
        await OfAsync("small", 8);
        await OfAsync("small", 8);
        Assert.Equal(1, draws);
        Assert.Equal(11, (await OfAsync("large", 11)).Png[0].Length);
        Assert.Equal(11, (await OfAsync("large", 11)).Png[0].Length);
        Assert.Equal(3, draws);
    }

    [DatabaseFact]
    public async Task Whoever_may_not_see_the_prices_gets_no_link_to_the_paper_that_shows_them()
    {
        await app.SetPublicUrlAsync();
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var packer = TestActors.Person(company, SalesModule.DeliveriesRead, SalesModule.DeliveriesWrite); // no order, no price
        await app.DeliveryPricesAsync(company, true);
        var delivery = await app.DeliveryForMailAsync(admin, DispatchKit.Address());
        var token = (await app.SharesAsync(admin, s => s.CreateAsync(delivery.Id, new ShareInput(RecipientName: "Frau Elb")))).Url![^36..];

        // what counts is the paper that was stored, not what the setting says today
        await app.DeliveryPricesAsync(company, false);
        var share = Assert.Single(await app.SharesAsync(packer, s => s.ListAsync(delivery.Id)));
        Assert.Equal((ShareState.Active, null), (share.State, share.Url));
        Assert.Equal("forbidden", await CodeAsync(() => app.SharesAsync(packer, s => s.CreateAsync(delivery.Id, new ShareInput()))));
        Assert.Single(await app.SharesAsync(admin, s => s.ListAsync(delivery.Id)));

        var api = "/api/apps/v1/sales/deliveries/" + delivery.Id + "/shares";
        using var client = app.ClientAs(packer);
        Assert.DoesNotContain(token, await client.GetStringAsync(new Uri(api, UriKind.Relative)), StringComparison.OrdinalIgnoreCase);
        using (var refused = await client.PostJsonAsync(api, new ShareInput()))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(client, "/doc/Share?id=" + delivery.Id));
        var tab = await client.AssertPageAsync("/doc/Dispatch?id=" + delivery.Id);
        Assert.All([token, "/doc/Share?", "data-share-link"], t => Assert.DoesNotContain(t, tab, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Frau Elb", tab, StringComparison.Ordinal);
        var view = await client.AssertPageAsync("/sales/Deliveries/Details?id=" + delivery.Id);
        Assert.DoesNotContain("/doc/Share?", view, StringComparison.Ordinal);
        Assert.Contains("/doc/Send?", view, StringComparison.Ordinal);

        // who sees the prices, and a paper without them: nothing changes
        using var all = app.ClientAs(admin);
        Assert.Contains("/doc/Share?", await all.AssertPageAsync("/sales/Deliveries/Details?id=" + delivery.Id), StringComparison.Ordinal);
        var plain = await app.DeliveryForMailAsync(admin, DispatchKit.Address());
        Assert.NotNull((await app.SharesAsync(packer, s => s.CreateAsync(plain.Id, new ShareInput()))).Url);
        Assert.NotNull(Assert.Single(await app.SharesAsync(packer, s => s.ListAsync(plain.Id))).Url);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "/doc/Share?id=" + plain.Id));
        Assert.Contains("/doc/Share?", await client.AssertPageAsync("/sales/Deliveries/Details?id=" + plain.Id), StringComparison.Ordinal);

        // ending a link needs no price
        Assert.Equal(ShareState.Revoked, (await app.SharesAsync(packer, s => s.RevokeAsync(share.Id))).State);
    }

    [GeneratedRegex("<img [^>]*data-shared-page=\"\\d+\"[^>]*>")]
    private static partial Regex PictureRegex();

    private static string PathOf(ShareDto share) => share.Url![DispatchKit.PublicUrl.Length..];

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string address)
    {
        using var response = await client.GetAsync(new Uri(address, UriKind.Relative));
        return response.StatusCode;
    }
}
