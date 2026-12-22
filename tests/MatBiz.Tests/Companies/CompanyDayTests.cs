using MatBiz.Contacts;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Numbers;
using MatBiz.Contracts.Todos;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Platform;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatBiz.Tests.Contacts;
using MatBiz.Tests.Items;
using MatBiz.Tests.Support;
using MatBiz.Web.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Companies;

/// <summary>
/// The business day (R-01, documents-17): today in the time zone of the company, for numbers, prices, tasks and the platform, wherever the
/// person sits. The day of a document is tested beside the documents (<c>DocumentDraftTests</c>).
/// </summary>
public sealed class CompanyDayTests
{
    [DatabaseFact]
    public async Task Today_is_the_day_of_the_company_wherever_the_person_sits()
    {
        await using var app = new BizFactory();
        var company = await app.CreateCompanyAsync("Tagesgrenze");
        var admin = TestActors.Admin(company.Id);
        await app.AsAsync(admin, async sp =>
        {
            var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await sp.GetRequiredService<CompanyService>().SaveAsync(current.Id, current.ToInput() with { TimeZone = "Pacific/Auckland" }, current.Revision);
        });

        // the first morning of 2027 in Auckland, the last evening of 2026 where the person sits (Berlin)
        app.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 31, 20, 0, 0, TimeSpan.Zero));
        var newYear = new DateOnly(2027, 1, 1);

        // numbers: the range on its page, a contact and an item
        var ranges = await app.AsAsync(admin, async sp =>
        {
            var service = sp.GetRequiredService<NumberRangeService>();
            var contacts = await service.SaveAsync(ContactsModule.NumberRange, new NumberRangeInput("K-{YYYY}-{NNN}"));
            var goods = await service.SaveAsync(ItemsModule.GoodsRange, new NumberRangeInput("A-{YYYY}-{NNN}"));
            return (contacts.Next, goods.Next);
        });
        Assert.Equal(("K-2027-001", "A-2027-001"), ranges);
        Assert.Equal("K-2027-001", await app.ContactsAsync(admin, c => c.PeekNumberAsync()));
        Assert.Equal("K-2027-001", (await app.CreateContactAsync(admin, ContactKit.Company("Kiwi"))).Number);
        Assert.Equal("A-2027-001", await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().PeekNumberAsync(ItemKind.Goods)));

        // a price that begins with the year holds
        using var client = app.ClientAs(admin);
        var item = await ItemsFactory.PostAsync(client, new { name = "Kabel", salesPrice = 100m });
        Assert.Equal("A-2027-001", item.Number);
        await client.PostJsonAsync<object, ItemPriceDto>($"/api/apps/v1/items/{item.Id}/prices", new { minQuantity = 1m, price = 80m, validFrom = newYear });
        Assert.Equal(80m, (await client.GetJsonAsync<ItemLine>($"/api/apps/v1/items/{item.Id}/line?quantity=1")).UnitPrice);

        // a task of that day is due, for the person and for the platform
        await app.AsAsync(admin, sp => sp.GetRequiredService<ITodos>().CreateAsync(new TodoInput("Inventur") { DueDate = newYear }));
        Assert.Equal(1, await app.AsAsync(admin, sp => sp.GetRequiredService<ITodos>().DueCountAsync()));
        Assert.True((await app.AsAsync(admin, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Single(t => t.DueDate == newYear).IsDue);
        var tile = Assert.Single(await app.AsAsync(TestActors.System(null), sp => sp.GetServices<IPlatformStateSource>().OfType<TodoPlatformValues>().Single().ReadAsync()));
        Assert.Equal("warn", tile.Level);
    }

    /// <summary>The zone is part of the company's master data (<c>/Company</c>); a second one in the settings would only contradict it.</summary>
    [Fact]
    public void The_settings_have_no_time_zone_beside_the_one_of_the_company()
    {
        Assert.DoesNotContain(KernelSettings.Definitions, d => d.Key.Contains("timeZone", StringComparison.OrdinalIgnoreCase));

        // and no text of the settings promises one
        var texts = TextCatalog.Entries(typeof(MatBizWeb).Assembly).Where(e => e.File == "settings").ToList();
        Assert.NotEmpty(texts);
        Assert.DoesNotContain(texts, e => e.Text.Contains("Zeitzone", StringComparison.OrdinalIgnoreCase) || e.Text.Contains("time zone", StringComparison.OrdinalIgnoreCase));
    }
}
