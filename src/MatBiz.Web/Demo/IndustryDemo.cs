using System.Globalization;
using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Companies;
using MatBiz.Invoicing.Business;
using MatBiz.Items.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Payments.Business;
using MatBiz.Purchasing.Business;
using MatBiz.Stock.Business;

namespace MatBiz.Web.Demo;

/// <summary>
/// What the sample companies of the industries of B-04 have in common: the company made with its industry like any new one, and its first records, through the public services
/// of the modules. A record is looked up on its own by its name through the list; documents are written only when the company has none of their kind. Every date follows today.
/// </summary>
/// <remarks>It delivers no event: an open item is opened at once, what the stock hears of an order follows when the app runs.</remarks>
internal sealed class IndustryDemo(IServiceProvider services, DateOnly today, CancellationToken ct)
{
    private readonly IDocuments _documents = services.GetRequiredService<IDocuments>();
    private readonly IDocumentEditor _editor = services.GetRequiredService<IDocumentEditor>();

    /// <summary>The company <paramref name="input"/> describes, made once with <paramref name="edition"/>, remembered under <paramref name="key"/>, and filled by <paramref name="seed"/> in a scope that acts in it.</summary>
    public static async Task SeedAsync(
        CompanyService companies, CompanyCreationService creation, IServiceScopeFactory scopes, DemoContext context, string key, string edition, CompanyInput input,
        Func<IServiceProvider, IndustryDemo, Task> seed, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var slug = Slug.From(input.Name!);
        var found = (await companies.ListAsync(new CompanyQuery(Search: slug), ct)).Items.FirstOrDefault(c => c.Slug == slug);
        var appId = found?.Id
            ?? (await creation.CreateAsync(input with { Slug = slug, Country = "DE", Language = "de", TimeZone = "Europe/Berlin" }, edition, ct)).CompanyId;
        var id = await companies.IdOfAsync(appId, ct) ?? throw new InvalidOperationException("The sample company is gone.");
        context.Remember(key, id);
        context.Remember(key, appId);
        await using var scope = scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(id)))
        {
            await seed(scope.ServiceProvider, new IndustryDemo(scope.ServiceProvider, context.Today, ct));
        }
    }

    public async Task BankAccountAsync(string bank, string iban, string bic)
    {
        var companies = services.GetRequiredService<CompanyService>();
        if ((await companies.BankAccountsAsync(ct)).Count == 0)
        {
            await companies.SaveBankAccountAsync(new BankAccountInput(null, "Gesch\u00e4ftskonto", bank, iban, bic, null, IsDefault: true), revision: null, ct);
        }
    }

    public async Task<Guid> ContactAsync(ContactInput input)
    {
        var contacts = services.GetRequiredService<ContactService>();
        return (await contacts.ListAsync(new ContactQuery(Search: input.Name), ct)).Items.FirstOrDefault(c => c.Name == input.Name)?.Id
            ?? (await contacts.CreateAsync(input with { IsCustomer = !input.IsSupplier }, ct)).Id;
    }

    /// <summary>The item, and whether it was made just now.</summary>
    public async Task<(Guid Id, bool IsNew)> ItemAsync(ItemInput input)
    {
        var items = services.GetRequiredService<ItemService>();
        return (await items.ListAsync(new ItemQuery(Search: input.Name), ct)).Items.FirstOrDefault(i => i.Name == input.Name) is { } found
            ? (found.Id, false)
            : ((await items.CreateAsync(input, ct)).Id, true);
    }

    /// <summary>What was counted so many days ago, at its cost.</summary>
    public Task CountedAsync(Guid item, decimal quantity, decimal cost, int daysAgo, IReadOnlyDictionary<string, JsonElement>? extensions = null) => services.GetRequiredService<StockService>().BookAsync(
        new BookingInput { ItemId = item, Quantity = quantity, UnitCost = cost, MovementDate = today.AddDays(-daysAgo), Note = "Anfangsbestand", Extensions = extensions }, ct);

    public Task ReorderAsync(Guid item, decimal level, decimal target) =>
        services.GetRequiredService<StockService>().SetReorderLevelAsync(item, new ReorderInput { ReorderLevel = level, TargetLevel = target }, ct);

    /// <summary>What <paramref name="supplier"/> takes for an item, its preferred supplier.</summary>
    public Task ConditionAsync(Guid supplier, Guid item, string sku, decimal price, int days) => services.GetRequiredService<ConditionService>().SaveAsync(
        new SupplierConditionInput { SupplierId = supplier, ItemId = item, SupplierSku = sku, Price = price, LeadTimeDays = days, IsPreferred = true }, create: true, ct);

    public async Task<bool> HasNoneAsync(string type) => (await _documents.SummaryAsync(new DocumentQuery(type), ct)).Count == 0;

    /// <summary>An invoice issued so many days ago, its open item, and its payment. Call it in the order of the dates, as the numbers count.</summary>
    public async Task<DocumentDto> InvoiceAsync(Guid customer, int daysAgo, string subject, (Guid Item, decimal Quantity)[] lines, int? paidDaysAgo = null)
    {
        var draft = await WriteAsync(InvoicingDocuments.Invoice, services.GetRequiredService<InvoicingDefaults>().Invoice, customer, today.AddDays(-daysAgo), subject, lines);
        var issued = await _documents.TransitionAsync(draft.Id, InvoiceActions.Issue, draft.Revision, ct: ct);
        var open = await services.GetRequiredService<OpenItemService>().ForDocumentAsync(issued.Id, ct);
        if (paidDaysAgo is { } days && open is not null)
        {
            await services.GetRequiredService<PaymentService>().RecordAsync(
                new PaymentInput
                {
                    Date = today.AddDays(-days),
                    Amount = open.Item.Open,
                    Method = "transfer",
                    Reference = open.Item.DocumentNumber,
                    Allocations = [new AllocationInput(open.Item.Id, open.Item.Open)],
                },
                ct);
        }

        return issued;
    }

    /// <summary>An order placed so many days ago, its goods expected in <paramref name="expectedIn"/> days (below 0: they are late).</summary>
    public async Task PlaceAsync(Guid supplier, int daysAgo, int expectedIn, string subject, params (Guid Item, decimal Quantity)[] lines)
    {
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            [PurchasingDocuments.ExpectedDate] = JsonSerializer.SerializeToElement(today.AddDays(expectedIn).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        };
        var order = await WriteAsync(PurchasingDocuments.Order, services.GetRequiredService<PurchasingDefaults>().Order, supplier, today.AddDays(-daysAgo), subject, lines, fields);
        await _documents.TransitionAsync(order.Id, PurchaseOrderActions.Place, order.Revision, ct: ct);
    }

    /// <summary>A draft with the contact, the prices and the tax the editor proposes.</summary>
    public async Task<DocumentDto> WriteAsync(
        string type, DocumentDefaults defaults, Guid contact, DateOnly date, string subject, (Guid Item, decimal Quantity)[] lines, IReadOnlyDictionary<string, JsonElement>? fields = null)
    {
        var input = await _editor.NewAsync(type, defaults, ct) with { DocumentDate = date, Subject = subject };
        if (type == InvoicingDocuments.Invoice)
        {
            input = input with { SupplyDate = date };
        }

        input = await _editor.ApplyContactAsync(type, input, contact, ct: ct);
        if (fields is not null)
        {
            var all = new Dictionary<string, JsonElement>(input.Fields ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal);
            foreach (var (key, value) in fields)
            {
                all[key] = value;
            }

            input = input with { Fields = all };
        }

        var written = new List<DocumentLineInput>();
        foreach (var (item, quantity) in lines)
        {
            written.Add(await _editor.ResolveLineAsync(type, input, item, quantity, ct: ct));
        }

        return await _documents.CreateAsync(type, input with { Lines = written }, ct);
    }

    /// <summary>Values of custom fields: texts, switches, numbers and lists.</summary>
    public static JsonElement Values(params (string Key, object Value)[] values) => JsonSerializer.SerializeToElement(values.ToDictionary(v => v.Key, v => v.Value));
}
