using System.Collections.Concurrent;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Documents;
using MatBiz.Items.Business;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Sales;

/// <summary>
/// The app of the tests of quotes and orders (V-06): the module with the real contacts and items, and the test module <c>follow</c> whose type
/// <c>follow.delivery</c> is made from orders, as the delivery note (W-02) and the invoice (V-09) will be.
/// </summary>
public sealed class SalesFactory : BizFactory
{
    /// <summary>The API of the module.</summary>
    public const string Api = "/api/apps/v1/sales/";

    public SalesFactory()
        : base(services =>
        {
            services.AddSingleton<SalesProbe>();
            services.AddBizModule(new FollowModule());
        })
    {
    }

    /// <summary>What the step of the issue is told.</summary>
    public SalesProbe Probe => Services.GetRequiredService<SalesProbe>();

    /// <summary>A company of its own with every core module on.</summary>
    public async Task<long> CompanyAsync(string name = "Verkauf") => (await CreateCompanyAsync(name + " " + Guid.NewGuid().ToString("N")[..6])).Id;

    /// <summary>Runs <paramref name="action"/> with the documents as <paramref name="actor"/>.</summary>
    public Task<T> DocsAsync<T>(BizActor actor, Func<IDocuments, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<IDocuments>()));

    /// <summary>Runs <paramref name="action"/> with the module's service as <paramref name="actor"/>.</summary>
    public Task<T> SalesAsync<T>(BizActor actor, Func<SalesService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<SalesService>()));

    /// <summary>A customer with another address for deliveries and 14 days to pay.</summary>
    public Task<ContactDto> CustomerAsync(BizActor actor, string name = "Caf\u00e9 Elbblick") => AsAsync(actor, async sp =>
    {
        var contact = await sp.GetRequiredService<ContactService>().CreateAsync(new ContactInput
        {
            Kind = ContactKind.Company, Name = name, IsCustomer = true, Street = "Elbchaussee 211", PostalCode = "22605", City = "Hamburg", Country = "DE", PaymentTermDays = 14,
        });
        await sp.GetRequiredService<AddressService>().SaveAsync(
            contact.Id,
            new AddressInput { Kind = AddressKind.Shipping, Name = "Anlieferung Hof", Street = "Elbchaussee 209", PostalCode = "22605", City = "Hamburg" });
        return contact;
    });

    /// <summary>An item with its price and purchase price (net).</summary>
    public Task<ItemDto> ItemAsync(BizActor actor, string number, string name, decimal price, decimal? purchase = null) =>
        AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Number = number, Name = name, SalesPrice = price, PurchasePrice = purchase }));

    /// <summary>A new document of <paramref name="typeId"/> for <paramref name="contact"/> with the module's defaults, as the editor starts it.</summary>
    public Task<DocumentInput> InputAsync(BizActor actor, string typeId, Guid contact, params DocumentLineInput[] lines) => AsAsync(actor, async sp =>
        await sp.GetRequiredService<IDocumentEditor>().PrepareAsync(typeId, new PrepareInput(contact), sp.GetRequiredService<SalesDefaults>().For(typeId)) with { Lines = lines });

    /// <summary>A draft of a quote for a new customer; one line of 2 × 100.00 when none is given.</summary>
    public async Task<DocumentDto> QuoteAsync(BizActor actor, params DocumentLineInput[] lines)
    {
        var customer = await CustomerAsync(actor);
        var input = await InputAsync(actor, SalesDocuments.Quote, customer.Id, lines.Length == 0 ? [Line("Lautsprecher", 2m, 100m)] : lines);
        return await DocsAsync(actor, d => d.CreateAsync(SalesDocuments.Quote, input));
    }

    /// <summary>A quote that is sent.</summary>
    public async Task<DocumentDto> SentQuoteAsync(BizActor actor, params DocumentLineInput[] lines) => await ActAsync(actor, await QuoteAsync(actor, lines), QuoteActions.Send);

    /// <summary>An open order without a quote; one line of 2 × 100.00 when none is given.</summary>
    public async Task<DocumentDto> OrderAsync(BizActor actor, params DocumentLineInput[] lines)
    {
        var customer = await CustomerAsync(actor);
        var input = await InputAsync(actor, SalesDocuments.Order, customer.Id, lines.Length == 0 ? [Line("Lautsprecher", 2m, 100m)] : lines);
        return await DocsAsync(actor, d => d.CreateAsync(SalesDocuments.Order, input));
    }

    /// <summary>Takes <paramref name="action"/> with the revision of <paramref name="document"/>.</summary>
    public Task<DocumentDto> ActAsync(BizActor actor, DocumentDto document, string action, string? reason = null) =>
        DocsAsync(actor, d => d.TransitionAsync(document.Id, action, document.Revision, reason));

    /// <summary>A line written by hand.</summary>
    public static DocumentLineInput Line(string name, decimal quantity, decimal price, decimal discount = 0m) =>
        new() { Name = name, Quantity = quantity, UnitPrice = price, DiscountPercent = discount, Unit = "Stk", RateClass = "standard" };

    /// <summary>A line of an item.</summary>
    public static DocumentLineInput Line(ItemDto item, decimal quantity, decimal discount = 0m) =>
        Line(item.Name, quantity, item.SalesPrice ?? 0m, discount) with { ItemId = item.Id, ItemNumber = item.Number };

    /// <summary>A line of text.</summary>
    public static DocumentLineInput TextLine(string text) => new() { Kind = DocumentLineKind.Text, Name = text };

    /// <summary>The lines of the mockup's quote (5500.20 with 10 % off the last one).</summary>
    public static DocumentLineInput[] MockupLines() =>
    [
        Line("Deckenlautsprecher DL-6", 8m, 89m), Line("Streaming-Verst\u00e4rker SV-100", 1m, 649m), Line("Lautsprecherkabel", 2m, 68m), Line("Subwoofer", 2m, 420m),
        Line("Montage", 24m, 85m), TextLine("Montage au\u00dferhalb der \u00d6ffnungszeiten."), Line("Plattenspieler PS-300", 1m, 1248m, 10m),
    ];

    /// <summary>The events of the module in the outbox for <paramref name="company"/>, oldest first.</summary>
    public Task<List<(string Type, string Payload)>> EventsAsync(long company) => AsAsync(TestActors.Admin(company), async sp =>
        (await sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking()
            .Where(m => m.CompanyId == company && m.Type.StartsWith("sales."))
            .OrderBy(m => m.Id).Select(m => new { m.Type, m.Payload }).ToListAsync())
        .Select(m => (m.Type, m.Payload)).ToList());

    /// <summary>Stores settings of the module in <paramref name="company"/>.</summary>
    public Task SetAsync(long company, params (string Key, string? Value)[] values) => AsAsync(TestActors.Admin(company), sp =>
        sp.GetRequiredService<SettingsService>().SaveAsync(ModuleIds.Sales, SettingScope.Company, new SettingsInput(values.ToDictionary(v => v.Key, v => v.Value))));

    /// <summary>Switches the module in <paramref name="company"/> off, runs <paramref name="action"/>, and on again.</summary>
    public async Task WhileOffAsync(long company, Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var admin = TestActors.Admin(company);
        await AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Sales));
        try
        {
            await action();
        }
        finally
        {
            await AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Sales, false));
        }
    }
}

/// <summary>The test classes that share one <see cref="SalesFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class SalesCollection : ICollectionFixture<SalesFactory>
{
    public const string Name = "sales";
}

/// <summary>What the step of the issue is told, per company.</summary>
public sealed class SalesProbe
{
    /// <summary>The issue fails in these companies.</summary>
    public ConcurrentDictionary<long, bool> FailingIssue { get; } = new();

    /// <summary>The issue of a document of <see cref="FollowModule.Delivery"/> waits this long in these companies.</summary>
    public ConcurrentDictionary<long, TimeSpan> IssueDelay { get; } = new();

    /// <summary>Set when an issue reached its step, per company.</summary>
    public ConcurrentDictionary<long, TaskCompletionSource> Reached { get; } = new();
}

/// <summary>The test module <c>follow</c>: a document made from orders.</summary>
public sealed class FollowModule : BizModule
{
    public const string ModuleKey = "follow";

    /// <summary>The type made from orders.</summary>
    public const string Delivery = "follow.delivery";

    public const string Read = "follow.read";

    public const string Write = "follow.write";

    public override string Id => ModuleKey;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 90;

    public static DocumentTypeDefinition DeliveryType { get; } = new()
    {
        Id = Delivery,
        ApiSegment = "deliveries",
        NameKey = "follow.Delivery",
        TitleKey = "follow.Delivery",
        NumberRange = Delivery,
        DefaultPattern = "FL-{NNNN}",
        States =
        [
            new("draft", DocumentPhase.Draft, "follow.State.Draft"),
            new("open", DocumentPhase.Issued, "follow.State.Open"),
            new("void", DocumentPhase.Cancelled, "follow.State.Void"),
        ],
        Transitions = [new("issue", "draft", "open", DocumentEffect.Issue), new("withdraw", "open", "void", DocumentEffect.Cancel)],
        Predecessors = [SalesDocuments.Order],
        ReadPermission = Read,
        WritePermission = Write,
        IssuePermission = Write,
        DeletePermission = Write,
    };

    public override void Describe(ModuleBuilder module) => module
        .Right(Read, "follow.Right.Read", RightLevel.Viewer)
        .Right(Write, "follow.Right.Write", RightLevel.Staff)
        .DocumentType(DeliveryType)
        .DocumentIssueStep<FollowIssueStep>();
}

/// <summary>A step of every issue, steered by <see cref="SalesProbe"/>.</summary>
public sealed class FollowIssueStep(SalesProbe probe, IBizHost host) : IDocumentIssueStep
{
    public async Task OnIssuingAsync(DocumentIssueContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (host.Actor.CompanyId is not { } company)
        {
            return;
        }

        if (probe.FailingIssue.ContainsKey(company))
        {
            throw new InvalidOperationException("The PDF could not be made.");
        }

        if (context.Type.Id == FollowModule.Delivery && probe.IssueDelay.TryGetValue(company, out var delay))
        {
            probe.Reached.GetOrAdd(company, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
            await Task.Delay(delay, ct);
        }
    }
}
