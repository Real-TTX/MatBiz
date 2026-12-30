using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Stock;
using MatBiz.Items.Business;
using MatBiz.Kernel.Hosting;
using MatBiz.Pricelists.Business;
using MatBiz.Pricelists.Data;
using MatBiz.Stock.Business;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Pricelists;

/// <summary>Where in the stock an item lies (E-15).</summary>
[Collection(PaymentsCollection.Name)]
public sealed class BinTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task An_item_has_one_bin_per_location()
    {
        var admin = await app.WholesaleAsync(stock: true);
        var item = await app.ArticleAsync(admin, "Kabel", 1m);
        var main = (await app.BinsAsync(admin, b => b.LocationsAsync()))[0];
        var north = await app.AsAsync(admin, sp => sp.GetRequiredService<LocationService>().SaveAsync(new LocationInput { Code = "NORD", Name = "Lager Nord" }));
        var (a, b) = (await BinAsync(admin, main.Id, "A-03-2"), await BinAsync(admin, main.Id, "B-01"));
        var far = await BinAsync(admin, north.Id, "a-03-2");

        await app.BinsAsync(admin, s => s.AssignAsync(item, main.Id, a.Id));
        await app.BinsAsync(admin, s => s.AssignAsync(item, north.Id, far.Id));
        var moved = await app.BinsAsync(admin, s => s.AssignAsync(item, main.Id, b.Id));
        Assert.Equal("B-01", moved.BinCode);
        var places = await app.BinsAsync(admin, s => s.ForItemAsync(item));
        Assert.Equal([(main.Id, "B-01"), (north.Id, "a-03-2")], places.OrderBy(p => p.LocationId != main.Id).Select(p => (p.LocationId, p.BinCode!)));
        Assert.Equal((0, 1), ((await app.BinsAsync(admin, s => s.FindAsync(a.Id)))!.Items, (await app.BinsAsync(admin, s => s.FindAsync(b.Id)))!.Items));

        // a bin of another location, one out of use, an item that does not lie anywhere
        Assert.Equal("unknown_bin", await CodeAsync(() => app.BinsAsync(admin, s => s.AssignAsync(item, main.Id, far.Id))));
        await app.BinsAsync(admin, s => s.SaveAsync(new BinInput { Id = a.Id, LocationId = main.Id, Code = a.Code, IsActive = false }));
        Assert.Equal("unknown_bin", await CodeAsync(() => app.BinsAsync(admin, s => s.AssignAsync(item, main.Id, a.Id))));
        var service = await app.ArticleAsync(admin, "Montage", 1m, kind: Contracts.Items.ItemKind.Service);
        Assert.Equal("not_found", await CodeAsync(() => app.BinsAsync(admin, s => s.AssignAsync(service, main.Id, b.Id))));

        // two tabs: the older one is told; a bin with items is not deleted, an empty one is
        await Assert.ThrowsAsync<BizConflictException>(() => app.BinsAsync(admin, s => s.AssignAsync(item, main.Id, null, 0)));
        Assert.Equal("bin_in_use", await CodeAsync(() => app.BinsAsync(admin, s => s.RemoveAsync(b.Id))));
        await app.BinsAsync(admin, s => s.AssignAsync(item, main.Id, null, moved.Revision));
        await app.BinsAsync(admin, s => s.RemoveAsync(b.Id));
        Assert.Null(await app.BinsAsync(admin, s => s.FindAsync(b.Id)));
        Assert.Equal(1, (await app.BinsAsync(admin, s => s.ForItemAsync(item))).Count(p => p.BinId is not null));
    }

    [DatabaseFact]
    public async Task Two_people_put_one_item_somewhere_at_the_same_moment()
    {
        var admin = await app.WholesaleAsync(stock: true);
        var item = await app.ArticleAsync(admin, "Kabel", 1m);
        var main = (await app.BinsAsync(admin, b => b.LocationsAsync()))[0];
        var bins = new List<BinDto>();
        for (var i = 0; i < 4; i++)
        {
            bins.Add(await BinAsync(admin, main.Id, "R" + i));
        }

        await Task.WhenAll(bins.Select(b => app.BinsAsync(admin, s => s.AssignAsync(item, main.Id, b.Id))));
        Assert.Equal(1, (await app.BinsAsync(admin, s => s.ListAsync(new ListRequest()))).Items.Sum(b => b.Items));
    }

    [DatabaseFact]
    public async Task A_short_name_is_there_once_per_location_and_without_the_stock_there_are_no_bins()
    {
        var admin = await app.WholesaleAsync(stock: true);
        var main = (await app.BinsAsync(admin, b => b.LocationsAsync()))[0];
        var bin = await BinAsync(admin, main.Id, "A-1");
        Assert.Equal("code_exists", await CodeAsync(() => BinAsync(admin, main.Id, "a-1")));
        Assert.Equal("required", await CodeAsync(() => BinAsync(admin, main.Id, " ")));
        Assert.Equal("too_long", await CodeAsync(() => BinAsync(admin, main.Id, new string('x', 31))));
        Assert.Equal("unknown_location", await CodeAsync(() => BinAsync(admin, Guid.NewGuid(), "B-1")));
        await app.BinsAsync(admin, s => s.SaveAsync(new BinInput { Id = bin.Id, LocationId = main.Id, Code = "A-2", Revision = bin.Revision }));
        await Assert.ThrowsAsync<BizConflictException>(() => app.BinsAsync(admin, s => s.SaveAsync(new BinInput { Id = bin.Id, LocationId = main.Id, Code = "A-3", Revision = bin.Revision })));

        using var client = app.ClientAs(admin);
        Assert.Contains("href=\"/pricelists/Bins\"", await client.GetStringAsync(new Uri("/pricelists", UriKind.Relative)), StringComparison.Ordinal);
        await app.WhileOffAsync(admin.CompanyId!.Value, ModuleIds.Stock, async () =>
        {
            Assert.Equal("module_off", await CodeAsync(() => app.BinsAsync(admin, s => s.ListAsync(new ListRequest()))));
            using var answer = await client.GetAsync(new Uri("/pricelists/Bins", UriKind.Relative));
            Assert.Equal(System.Net.HttpStatusCode.NotFound, answer.StatusCode);
            Assert.DoesNotContain("href=\"/pricelists/Bins\"", await client.GetStringAsync(new Uri("/pricelists", UriKind.Relative)), StringComparison.Ordinal);
        });
        Assert.Equal("A-2", (await app.BinsAsync(admin, s => s.FindAsync(bin.Id)))!.Code);
    }

    [DatabaseFact]
    public async Task Without_a_location_the_pages_say_what_is_missing()
    {
        var admin = await app.WholesaleAsync();
        await app.TurnAsync(admin, ModuleIds.Stock, true);
        var item = await app.ArticleAsync(admin, "Kabel", 1m);
        using var client = app.ClientAs(admin);
        foreach (var page in new[] { "/pricelists/Bins", "/pricelists/Bins/Edit", "/pricelists/ItemBins?id=" + item })
        {
            var html = await client.GetStringAsync(new Uri(page, UriKind.Relative));
            Assert.Contains("data-no-location", html, StringComparison.Ordinal);
            Assert.DoesNotContain("name=\"Code\"", html, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task A_bin_of_a_location_out_of_use_is_not_found_and_not_changed()
    {
        var admin = await app.WholesaleAsync(stock: true);
        var item = await app.ArticleAsync(admin, "Kabel", 1m);
        var input = new LocationInput { Code = "AUSSEN", Name = "Aussenlager" };
        var outside = await app.AsAsync(admin, sp => sp.GetRequiredService<LocationService>().SaveAsync(input));
        var bin = await BinAsync(admin, outside.Id, "A-1");
        await SwitchAsync(false);
        Assert.Equal("not_found", await CodeAsync(() => app.BinsAsync(admin, s => s.SaveAsync(new BinInput { Id = bin.Id, LocationId = outside.Id, Code = "A-2", Revision = bin.Revision }))));
        Assert.Equal("unknown_location", await CodeAsync(() => app.BinsAsync(admin, s => s.AssignAsync(item, outside.Id, bin.Id))));
        Assert.Equal("unknown_location", await CodeAsync(() => BinAsync(admin, outside.Id, "A-3")));

        // in use again: as it was, and the revision the client knows still counts
        await SwitchAsync(true);
        Assert.Equal(("A-1", bin.Revision), (await app.BinsAsync(admin, s => s.FindAsync(bin.Id)))! is var back ? (back.Code, back.Revision) : default);
        Assert.Equal("A-2", (await app.BinsAsync(admin, s => s.SaveAsync(new BinInput { Id = bin.Id, LocationId = outside.Id, Code = "A-2", Revision = bin.Revision }))).Code);

        Task SwitchAsync(bool on) => app.AsAsync(admin, sp => sp.GetRequiredService<LocationService>().SaveAsync(input with { Id = outside.Id, IsActive = on }));
    }

    [DatabaseFact]
    public async Task What_was_deleted_while_the_module_was_off_is_gone_when_it_comes_back()
    {
        var admin = await app.WholesaleAsync(stock: true);
        var (contact, stays) = (await app.CustomerAsync(admin), await app.CustomerAsync(admin));
        var (item, kept) = (await app.ArticleAsync(admin, "Kabel", 1m), await app.ArticleAsync(admin, "Stecker", 1m));
        var main = (await app.BinsAsync(admin, b => b.LocationsAsync()))[0];
        var (bin, other) = (await BinAsync(admin, main.Id, "A-1"), await BinAsync(admin, main.Id, "A-2"));
        await app.BinsAsync(admin, s => s.AssignAsync(item, main.Id, bin.Id));
        await app.BinsAsync(admin, s => s.AssignAsync(kept, main.Id, other.Id));
        var list = await app.PriceListAsync(admin, "W", prices: [(item, 1m), (kept, 2m)]);
        await app.ForContactAsync(admin, list.Id, contact);
        await app.ForContactAsync(admin, list.Id, stays);
        await app.LimitAsync(admin, contact, 100m, "Zahlt nicht");
        await app.LimitAsync(admin, stays, 100m);
        await app.DispatchAsync();
        await app.WhileOffAsync(admin.CompanyId!.Value, ModuleIds.Pricelists, async () =>
        {
            await app.AsAsync(admin, async sp =>
            {
                await sp.GetRequiredService<ContactService>().DeleteAsync(contact);
                await sp.GetRequiredService<ItemService>().DeleteAsync(item);
            });
            await app.DispatchAsync();
        });
        var left = (await app.ListsAsync(admin, l => l.FindAsync(list.Id)))!;
        Assert.Equal((1, 1), (left.Lines, left.Assignments));
        Assert.Equal((0, 1), ((await app.BinsAsync(admin, s => s.FindAsync(bin.Id)))!.Items, (await app.BinsAsync(admin, s => s.FindAsync(other.Id)))!.Items));
        await app.BinsAsync(admin, s => s.RemoveAsync(bin.Id));
        Assert.Equal([stays], await app.AsAsync(admin, sp => sp.GetRequiredService<PricelistsDbContext>().CreditAccount.Select(a => a.ContactId).ToListAsync()));
    }

    private Task<BinDto> BinAsync(BizActor admin, Guid location, string code) => app.BinsAsync(admin, s => s.SaveAsync(new BinInput { LocationId = location, Code = code }));
}
