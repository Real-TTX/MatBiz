using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Stock;
using MatBiz.Stock;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tests.Stock;

/// <summary>Stocktakes and locations (W-01): only differences are booked, what is posted never changes, a location in use stays.</summary>
[Collection(StockCollection.Name)]
public sealed class StocktakeTests(StockFactory app)
{
    [DatabaseFact]
    public async Task A_posted_stocktake_books_only_the_differences_and_never_changes()
    {
        var (company, admin) = await app.CompanyAsync("Inventur");
        var a = await app.ItemAsync(admin, "Anlage");
        var b = await app.ItemAsync(admin, "Box");
        var c = await app.ItemAsync(admin, "Clip");
        var found = await app.ItemAsync(admin, "Dose");
        foreach (var item in new[] { a, b, c })
        {
            await app.BookAsync(admin, item.Id, 5m, 10m);
        }

        var take = await app.StocktakesAsync(admin, t => t.StartAsync(new StocktakeStartInput()));
        Assert.Equal([("Anlage", 5m), ("Box", 5m), ("Clip", 5m)], take.Items.Select(l => (l.ItemName, l.Expected)));
        await StockFactory.RefusedAsync("stocktake_open", () => app.StocktakesAsync(admin, t => t.StartAsync(new StocktakeStartInput())));
        await StockFactory.RefusedAsync("nothing_counted", () => app.StocktakesAsync(admin, t => t.PostAsync(take.Id)));

        // sold while counting: the books are read again with the count, so that is no difference
        await app.BookAsync(admin, a.Id, -1m);
        take = await app.StocktakesAsync(admin, t => t.SetCountsAsync(take.Id, new StocktakeCountsInput
        {
            Counts = [new StocktakeCountInput(a.Id, 4m), new StocktakeCountInput(b.Id, 3m), new StocktakeCountInput(found.Id, 2m)], Revision = take.Revision,
        }));
        Assert.Equal((4, 3, 2), (take.Lines, take.Counted, take.Differences));

        // sold after the count: the difference stays what it was
        await app.BookAsync(admin, b.Id, -1m);
        await StockFactory.RefusedAsync("conflict", () => app.StocktakesAsync(admin, t => t.PostAsync(take.Id, take.Revision - 1)));
        var posted = await app.StocktakesAsync(admin, t => t.PostAsync(take.Id, take.Revision));
        Assert.Equal((StocktakeStatus.Posted, 2), (posted.Status, posted.Differences));
        Assert.Equal((4m, 2m, 5m, 2m), (await OnHandAsync(admin, a.Id), await OnHandAsync(admin, b.Id), await OnHandAsync(admin, c.Id), await OnHandAsync(admin, found.Id)));
        var booked = (await app.StockAsync(admin, s => s.MovementsAsync(ListRequest.Default))).Items.Where(m => m.ReferenceId == take.Id).ToList();
        Assert.Equal([("Box", -2m), ("Dose", 2m)], booked.OrderBy(m => m.ItemName).Select(m => (m.ItemName, m.Quantity)));
        Assert.All(booked, m => Assert.Equal((StockMovementKind.Adjustment, StockModule.StocktakeType), (m.Kind, m.ReferenceType)));
        Assert.Equal(booked.Select(m => m.Id).Order(), posted.Items.Where(l => l.MovementId is not null).Select(l => l.MovementId!.Value).Order());

        // what is posted stays
        await StockFactory.RefusedAsync("stocktake_posted", () => app.StocktakesAsync(admin, t => t.PostAsync(take.Id)));
        await StockFactory.RefusedAsync("stocktake_posted", () => app.StocktakesAsync(admin, t => t.SetCountsAsync(take.Id, new StocktakeCountsInput { Counts = [new StocktakeCountInput(a.Id, 1m)] })));
        await StockFactory.RefusedAsync("stocktake_posted", () => app.StocktakesAsync(admin, async t =>
        {
            await t.DiscardAsync(take.Id);
            return 0;
        }));
        await app.DbAsync(company.Id, async db =>
        {
            var stored = await db.Stocktake.Include(s => s.Lines).SingleAsync(s => s.AppId == take.Id);
            stored.Lines.First().Counted = 99m;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            db.Stocktake.Remove(await db.Stocktake.SingleAsync(s => s.AppId == take.Id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            return 0;
        });
        Assert.True((await app.StocktakesAsync(admin, t => t.StartAsync(new StocktakeStartInput()))).Items.Count > 0);
    }

    [DatabaseFact]
    public async Task A_stocktake_that_would_go_below_zero_books_nothing_at_all()
    {
        var (_, admin) = await app.CompanyAsync("Alles oder nichts");
        var a = await app.ItemAsync(admin, "Anlage");
        var b = await app.ItemAsync(admin, "Box");
        await app.BookAsync(admin, a.Id, 5m);
        await app.BookAsync(admin, b.Id, 5m);
        var take = await app.StocktakesAsync(admin, t => t.StartAsync(new StocktakeStartInput()));
        await app.StocktakesAsync(admin, t => t.SetCountsAsync(take.Id, new StocktakeCountsInput { Counts = [new StocktakeCountInput(a.Id, 6m), new StocktakeCountInput(b.Id, 1m)] }));
        await app.BookAsync(admin, b.Id, -4m);
        var refusal = await StockFactory.RefusedAsync("below_zero", () => app.StocktakesAsync(admin, t => t.PostAsync(take.Id)));
        Assert.Contains("Box", refusal.Args.Select(a => a.ToString()));
        Assert.Equal((5m, 1m), (await OnHandAsync(admin, a.Id), await OnHandAsync(admin, b.Id)));

        // counted again it goes through; thrown away it books nothing
        await app.StocktakesAsync(admin, t => t.SetCountsAsync(take.Id, new StocktakeCountsInput { Counts = [new StocktakeCountInput(b.Id, 1m)] }));
        await app.StocktakesAsync(admin, async t =>
        {
            await t.DiscardAsync(take.Id);
            return 0;
        });
        Assert.Null(await app.StocktakesAsync(admin, t => t.GetAsync(take.Id)));
        Assert.Equal(5m, await OnHandAsync(admin, a.Id));
    }

    [DatabaseFact]
    public async Task A_location_in_use_stays_and_one_is_always_the_default()
    {
        var (_, admin) = await app.CompanyAsync("Orte");
        var (main, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin);
        Task<LocationDto> Save(LocationInput input) => app.LocationsAsync(admin, l => l.SaveAsync(input));
        Task Delete(Guid id) => app.LocationsAsync(admin, async l =>
        {
            await l.DeleteAsync(id);
            return 0;
        });

        await StockFactory.RefusedAsync("code_taken", () => Save(new LocationInput { Code = " nord ", Name = "Noch einer" }));
        await StockFactory.RefusedAsync("invalid_code", () => Save(new LocationInput { Code = "a b", Name = "Leer" }));
        await StockFactory.RefusedAsync("required", () => Save(new LocationInput { Code = "X" }));
        await StockFactory.RefusedAsync("default_required", () => Save(new LocationInput { Id = main.Id, Code = main.Code, Name = main.Name, IsActive = false }));
        await StockFactory.RefusedAsync("default_required", () => Delete(main.Id));

        // another becomes the default: there is always exactly one
        await Save(new LocationInput { Id = north.Id, Code = north.Code, Name = north.Name, IsDefault = true });
        Assert.Equal([("NORD", true), ("HL", false)], (await app.LocationsAsync(admin, l => l.ListAsync())).Select(l => (l.Code, l.IsDefault)));

        await app.BookAsync(admin, item.Id, 1m, location: main.Id);
        await StockFactory.RefusedAsync("location_in_use", () => Save(new LocationInput { Id = main.Id, Code = main.Code, Name = main.Name, IsActive = false }));
        await app.BookAsync(admin, item.Id, -1m, location: main.Id);
        await StockFactory.RefusedAsync("location_in_use", () => Delete(main.Id));
        Assert.False((await Save(new LocationInput { Id = main.Id, Code = main.Code, Name = main.Name, IsActive = false })).IsActive);
        await StockFactory.RefusedAsync("location_inactive", () => app.BookAsync(admin, item.Id, 1m, location: main.Id));
        Assert.Single(await app.LocationsAsync(admin, l => l.ListAsync()));

        // an empty one goes
        var spare = await Save(new LocationInput { Code = "WEG", Name = "Weg" });
        await Delete(spare.Id);
        Assert.Null(await app.LocationsAsync(admin, l => l.GetAsync(spare.Id)));
    }

    private async Task<decimal> OnHandAsync(Kernel.Hosting.BizActor actor, Guid item) => (await app.LevelAsync(actor, item)).OnHand;
}
