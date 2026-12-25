using System.Collections.Concurrent;
using System.Text.Json;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents.Editing;

/// <summary>
/// The app of the tests of the document editor (V-05): the sample module with its type <c>sample.note</c> and its pages, the readers of contacts
/// and items replaced by <see cref="FakeContactReader"/> and <see cref="FakeItemReader"/> (their data in <see cref="EditorProbe"/>), and the test
/// module <c>vtest</c> with a price source (<see cref="TestPriceSource"/>) and an extension of the lines of sample notes (<see cref="SerialExtension"/>).
/// </summary>
public sealed class EditorFactory : BizFactory
{
    public EditorFactory()
        : base(services =>
        {
            services.AddSingleton<EditorProbe>();
            services.AddScoped<FakeContactReader>();
            services.AddScoped<FakeItemReader>();
            services.AddScoped<IContactReader>(sp => sp.GetRequiredService<FakeContactReader>());
            services.AddScoped<IItemReader>(sp => sp.GetRequiredService<FakeItemReader>());
            services.AddBizModule(new EditorTestModule());
        })
    {
    }

    /// <summary>The data of the fakes and the source.</summary>
    public EditorProbe Probe => Services.GetRequiredService<EditorProbe>();

    /// <summary>A company of its own (own choice: every core module, sample and <c>vtest</c> on), with a German VAT id.</summary>
    public async Task<long> CompanyAsync(string name = "Editor")
    {
        return await AsAsync(TestActors.System(null), async sp =>
        {
            var companies = sp.GetRequiredService<CompanyService>();
            var created = await sp.GetRequiredService<CompanyCreationService>().CreateAsync(
                new Contracts.Companies.CompanyInput { Name = name + " " + Guid.NewGuid().ToString("N")[..6], Country = "DE", VatId = "DE123456789", Currency = "EUR" },
                string.Empty);
            return await companies.IdOfAsync(created.CompanyId) ?? throw new InvalidOperationException("The company is gone.");
        });
    }

    /// <summary>Runs <paramref name="action"/> with the editor as <paramref name="actor"/>.</summary>
    public Task<T> EditorAsync<T>(BizActor actor, Func<IDocumentEditor, Task<T>> action) =>
        AsAsync(actor, sp => action(sp.GetRequiredService<IDocumentEditor>()));

    /// <summary>Runs <paramref name="action"/> with the documents as <paramref name="actor"/>.</summary>
    public Task<T> DocsAsync<T>(BizActor actor, Func<IDocuments, Task<T>> action) =>
        AsAsync(actor, sp => action(sp.GetRequiredService<IDocuments>()));

    /// <summary>
    /// An order (<see cref="EditorTestModule.OrderId"/>) made from an issued sample note with one line of <paramref name="item"/> at
    /// <paramref name="price"/> (net): its line has the price agreed in the note, as the chain of the documents stores it.
    /// </summary>
    public async Task<DocumentDto> OrderAsync(BizActor actor, Guid item, decimal price, decimal quantity = 1m)
    {
        var note = await DocsAsync(actor, d => d.CreateAsync(SampleModule.DocumentNote, new DocumentInput
        {
            Contact = new DocumentPartyDto { Name = "Kunde", Country = "DE", IsBusiness = true },
            BillingAddress = new DocumentAddressDto { Name = "Kunde", Street = "Elbchaussee 211", PostalCode = "22605", City = "Hamburg", Country = "DE" },
            Lines = [new DocumentLineInput { ItemId = item, Name = "Artikel", Quantity = quantity, UnitPrice = price, Unit = "Stk", RateClass = "standard" }],
        }));
        var issued = await DocsAsync(actor, d => d.TransitionAsync(note.Id, "issue", note.Revision));
        return await DocsAsync(actor, d => d.CreateSuccessorAsync(new SuccessorInput(EditorTestModule.OrderId, [issued.Id])));
    }

    /// <summary>Sets the setting <c>doc.priceRule</c> of <paramref name="company"/>.</summary>
    public Task SetPriceRuleAsync(long company, string rule) =>
        AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<Kernel.Settings.SettingsService>()
            .SaveAsync(KernelManifest.ModuleId, Contracts.Settings.SettingScope.Company, new Contracts.Settings.SettingsInput(new Dictionary<string, string?> { [DocumentEditor.PriceRuleSetting] = rule })));

    /// <summary>Switches <paramref name="module"/> in <paramref name="company"/> off, runs <paramref name="action"/>, and on again.</summary>
    public async Task WhileOffAsync(long company, string module, Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var admin = TestActors.Admin(company);
        await AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(module));
        try
        {
            await action();
        }
        finally
        {
            await AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(module, false));
        }
    }

    /// <summary>The mockup's six lines, one line of text and the discount 54.82 (DocumentMathTests: 5500.20, 5445.38, 1034.62, 6480.00).</summary>
    public static DocumentInput Mockup() => new()
    {
        Contact = new DocumentPartyDto { Name = "Caf\u00e9 Elbblick", Country = "DE", IsBusiness = true, Number = "K-10057" },
        BillingAddress = new DocumentAddressDto { Name = "Caf\u00e9 Elbblick", Street = "Elbchaussee 211", PostalCode = "22605", City = "Hamburg", Country = "DE" },
        DiscountAmount = 54.82m,
        Lines =
        [
            Line("Deckenlautsprecher DL-6", 8m, 89m),
            Line("Streaming-Verst\u00e4rker SV-100", 1m, 649m),
            Line("Lautsprecherkabel", 2m, 68m),
            Line("Plattenspieler PS-300", 1m, 840m),
            new DocumentLineInput { Kind = Domain.Documents.DocumentLineKind.Text, Name = "Montage au\u00dferhalb der \u00d6ffnungszeiten." },
            Line("Montage und Einmessung", 24m, 85m),
            Line("Buchpaket", 1m, 1123.20m),
        ],
    };

    private static DocumentLineInput Line(string name, decimal quantity, decimal price) =>
        new() { Name = name, Quantity = quantity, UnitPrice = price, Unit = "Stk", RateClass = "standard" };
}

/// <summary>The test classes that share one <see cref="EditorFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class EditorCollection : ICollectionFixture<EditorFactory>
{
    public const string Name = "editor";
}

/// <summary>An item of <see cref="FakeItemReader"/>: its sales price (net), further prices (from a quantity, for a group) and its purchase price.</summary>
public sealed record FakeItem(string Number, string Name, string UnitLabel, string RateClass, decimal? Price, decimal? PurchasePrice, params (decimal From, decimal Price, string? Group)[] Tiers);

/// <summary>What the fakes know and the price source offers.</summary>
public sealed class EditorProbe
{
    public ConcurrentDictionary<Guid, ContactSnapshot> Contacts { get; } = new();

    public ConcurrentDictionary<Guid, IReadOnlyList<ContactAddressRef>> Addresses { get; } = new();

    public ConcurrentDictionary<Guid, IReadOnlyList<ContactPersonRef>> Persons { get; } = new();

    public ConcurrentDictionary<Guid, FakeItem> Items { get; } = new();

    /// <summary>Whether the reader of items answers as if the module items were off (<see cref="FakeItemReader.Available"/>).</summary>
    public bool ItemsOff { get; set; }

    /// <summary>Whether the reader of contacts answers as if the module contacts were off (<see cref="FakeContactReader.Available"/>).</summary>
    public bool ContactsOff { get; set; }

    /// <summary>The prices of <see cref="TestPriceSource"/> by contact and item (net).</summary>
    public ConcurrentDictionary<(Guid Contact, Guid Item), decimal> ContactPrices { get; } = new();
}

/// <summary>The contacts of <see cref="EditorProbe"/> as the module <c>contacts</c> would answer.</summary>
public sealed class FakeContactReader(EditorProbe probe) : IContactReader
{
    public bool Available => !probe.ContactsOff;

    public Task<ContactRef?> FindAsync(Guid appId, CancellationToken ct = default) =>
        Task.FromResult(probe.Contacts.TryGetValue(appId, out var c) ? Ref(c) : null);

    public Task<IReadOnlyList<ContactRef>> FindManyAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ContactRef>>([.. probe.Contacts.Values.Where(c => appIds.Contains(c.AppId)).Select(Ref)]);

    public Task<IReadOnlyList<ContactRef>> SearchAsync(string? text, ContactRole? role = null, int max = 20, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ContactRef>>([.. probe.Contacts.Values
            .Where(c => string.IsNullOrWhiteSpace(text) || c.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || c.Number.Equals(text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.Name, StringComparer.Ordinal).Take(max).Select(Ref)]);

    public Task<ContactSnapshot?> SnapshotAsync(Guid appId, Guid? personAppId = null, CancellationToken ct = default)
    {
        if (!probe.Contacts.TryGetValue(appId, out var c))
        {
            return Task.FromResult<ContactSnapshot?>(null);
        }

        var persons = probe.Persons.GetValueOrDefault(appId) ?? [];
        var person = persons.FirstOrDefault(p => p.AppId == personAppId) ?? persons.FirstOrDefault(p => p.IsPrimary) ?? c.Person;
        return Task.FromResult<ContactSnapshot?>(c with { Person = person, Email = person?.Email ?? c.Email });
    }

    public Task<IReadOnlyList<ContactAddressRef>> AddressesAsync(Guid appId, CancellationToken ct = default) =>
        Task.FromResult(probe.Addresses.GetValueOrDefault(appId) ?? (probe.Contacts.TryGetValue(appId, out var c) ? [c.Billing] : []));

    public Task<IReadOnlyList<ContactPersonRef>> PersonsAsync(Guid appId, CancellationToken ct = default) =>
        Task.FromResult(probe.Persons.GetValueOrDefault(appId) ?? []);

    public Task<IReadOnlyList<ContactMatch>> MatchAsync(string? vatId, string? iban, string? name, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ContactMatch>>([]);

    private static ContactRef Ref(ContactSnapshot c) =>
        new(c.AppId, c.Number, c.Name, ContactKind.Company, true, false, ContactStatus.Active, c.Billing.City, c.Billing.Country, c.PriceGroup);
}

/// <summary>The items of <see cref="EditorProbe"/>: the lowest price that fits the quantity and the group (net; gross at 19 %).</summary>
public sealed class FakeItemReader(EditorProbe probe, IBizHost host) : IItemReader
{
    public bool Available => !probe.ItemsOff;

    public Task<ItemRef?> FindAsync(Guid appId, CancellationToken ct = default) =>
        Task.FromResult(probe.Items.TryGetValue(appId, out var i) ? Ref(appId, i) : null);

    public Task<IReadOnlyList<ItemRef>> FindManyAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ItemRef>>([.. appIds.Where(probe.Items.ContainsKey).Select(id => Ref(id, probe.Items[id]))]);

    public Task<IReadOnlyList<ItemRef>> SearchAsync(string text, int max = 20, ItemKind? kind = null, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ItemRef>>([.. probe.Items
            .Where(p => string.IsNullOrWhiteSpace(text) || p.Value.Number.Equals(text, StringComparison.OrdinalIgnoreCase) || p.Value.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Value.Number, StringComparer.Ordinal).Take(max).Select(p => Ref(p.Key, p.Value))]);

    public Task<ItemRef?> FindByNumberAsync(string number, CancellationToken ct = default) =>
        Task.FromResult(probe.Items.Where(p => p.Value.Number == number).Select(p => Ref(p.Key, p.Value)).FirstOrDefault());

    public Task<ItemLine?> LineAsync(ItemLineRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // as the module items: a gross price cannot be converted on a day before the first rate (2021)
        if (request.PriceMode == PriceMode.Gross && request.Day < new DateOnly(2021, 1, 1))
        {
            throw new Contracts.BizException("tax_rate_missing", "doc.Error.Number");
        }

        if (!probe.Items.TryGetValue(request.ItemAppId, out var item))
        {
            return Task.FromResult<ItemLine?>(null);
        }

        var fitting = item.Tiers.Where(t => request.Quantity >= t.From && (t.Group is null || t.Group == request.PriceGroup)).Select(t => (decimal?)t.Price).ToList();
        var net = fitting.Append(item.Price).Where(p => p is not null).Min();
        var price = net is { } n && request.PriceMode == PriceMode.Gross ? Rounding.Commercial(n * 1.19m, 2) : net;
        return Task.FromResult<ItemLine?>(new ItemLine(item.Number, item.Name, null, "stueck", price, item.RateClass, false, net != item.Price) { UnitLabel = item.UnitLabel });
    }

    public Task<IReadOnlyList<ItemImageDto>> ImagesAsync(Guid appId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ItemImageDto>>([]);

    public Task<IReadOnlyList<ItemRef>> VariantsAsync(Guid appId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ItemRef>>([]);

    public bool SeesPurchasePrices => host.Actor.Has(ItemRights.PurchasePrices);

    public Task<IReadOnlyList<TrackedItem>> TrackedAsync(string? search = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<TrackedItem>>([]);

    private ItemRef Ref(Guid id, FakeItem i) =>
        new(id, i.Number, i.Name, ItemKind.Goods, ItemStatus.Active, "stueck", i.RateClass, false, null, null, null, host.Actor.Has(ItemRights.PurchasePrices) ? i.PurchasePrice : null)
        {
            UnitLabel = i.UnitLabel,
        };
}

/// <summary>The test module <c>vtest</c>: a price source and an extension of the lines of sample notes.</summary>
public sealed class EditorTestModule : BizModule
{
    public const string ModuleKey = "vtest";

    public override string Id => ModuleKey;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 16;

    /// <summary>A type made from issued sample notes (an order from a quote): its lines carry the price agreed in the note (V-05c-3).</summary>
    public const string OrderId = "vtest.order";

    /// <summary>The right to read the orders, without the one to read the notes they are made from.</summary>
    public const string OrdersRead = "vtest.orders.read";

    /// <summary>The right to write the orders.</summary>
    public const string OrdersWrite = "vtest.orders.write";

    public static DocumentTypeDefinition OrderType { get; } = new()
    {
        Id = OrderId,
        ApiSegment = "vtest-orders",
        NameKey = "sample.Doc.Note",
        TitleKey = "sample.Doc.NoteTitle",
        ContactRole = "customer",
        NumberRange = OrderId,
        DefaultPattern = "VO-{NNNN}",
        States = [new("draft", DocumentPhase.Draft, "sample.Doc.State.Draft"), new("open", DocumentPhase.Issued, "sample.Doc.State.Open")],
        Transitions = [new("issue", "draft", "open", DocumentEffect.Issue)],
        Predecessors = [SampleModule.DocumentNote],
        ReadPermission = OrdersRead,
        WritePermission = OrdersWrite,
        IssuePermission = OrdersWrite,
        DeletePermission = OrdersWrite,
    };

    public override void Describe(ModuleBuilder module) => module
        .Right(OrdersRead, "vtest.Right.OrdersRead", RightLevel.Viewer)
        .Right(OrdersWrite, "vtest.Right.OrdersWrite", RightLevel.Staff)
        .PriceSource<TestPriceSource>()
        .LineExtension<SerialExtension>()
        .DocumentType(OrderType)
        .TaxProfileSource<TestTaxRates>();
}

/// <summary>The French standard rate of 20 % for the one-stop shop (V-05c-1), laid over the German profile.</summary>
public sealed class TestTaxRates : ITaxProfileSource
{
    public Task<TaxProfileData> DataAsync(Domain.Tax.TaxProfile profile, CancellationToken ct) =>
        Task.FromResult(new TaxProfileData([new Domain.Tax.TaxRate("FR", Domain.Tax.TaxRateClasses.Standard, 20m, new DateOnly(2021, 1, 1), null)], []));
}

/// <summary>The prices of contracts of <see cref="EditorProbe.ContactPrices"/>: for the contact (net, gross at 19 %).</summary>
public sealed class TestPriceSource(EditorProbe probe) : IPriceSource
{
    public Task<PriceOffer?> ResolveAsync(PriceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ContactId is not { } contact || !probe.ContactPrices.TryGetValue((contact, request.ItemId), out var net))
        {
            return Task.FromResult<PriceOffer?>(null);
        }

        var price = request.PriceMode == PriceMode.Gross ? Rounding.Commercial(net * 1.19m, 2) : net;
        return Task.FromResult<PriceOffer?>(new PriceOffer(price, "vtest.contract", "Rahmenvertrag", PriceSpecificity.Contact));
    }
}

/// <summary>
/// The extension <c>vtest.serial</c> on the lines of sample notes: a serial number; a draft refuses <c>bad</c>, the issue refuses <c>pending</c>.
/// </summary>
public sealed class SerialExtension : ILineExtension
{
    public string Id => "vtest.serial";

    public bool AppliesTo(LineScope scope) => scope.DocumentType == SampleModule.DocumentNote;

    public Task<IReadOnlyList<LineFieldDto>> FieldsAsync(LineContext line, JsonElement? data, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LineFieldDto>>([new LineFieldDto("serial", "Seriennummer", LineFieldType.Text, Serial(data), [])]);

    public Task<LineExtensionResult> ValidateAsync(LineContext line, JsonElement? data, LineStage stage, CancellationToken ct)
    {
        var serial = Serial(data);
        if (serial == "bad")
        {
            return Task.FromResult(LineExtensionResult.Fail("serial", "Seriennummer ungueltig"));
        }

        if (stage == LineStage.Commit && serial == "pending")
        {
            return Task.FromResult(LineExtensionResult.Fail("serial", "Seriennummer offen"));
        }

        return Task.FromResult(LineExtensionResult.Ok(serial is null ? null : JsonSerializer.SerializeToElement(new { serial })));
    }

    public Task<string?> PrintTextAsync(LineContext line, JsonElement? data, CancellationToken ct) => Task.FromResult<string?>(null);

    private static string? Serial(JsonElement? data) =>
        data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("serial", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
