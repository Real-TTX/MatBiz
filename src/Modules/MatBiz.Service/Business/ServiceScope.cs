using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Service;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Used;
using MatBiz.Domain;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Settings;
using MatBiz.Service.Data;
using MatBiz.Service.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Service.Business;

/// <summary>What the services of the module share in one call: who acts, today in the company, the settings, the other modules, the rows they hold.</summary>
internal sealed class ServiceScope(IServiceProvider services, ServiceDbContext db, IBizHost host, ICompanyClock clock, IModuleSettings<ServiceModule> settings)
{
    /// <summary>The right of the module contacts to read them.</summary>
    public const string ReadContacts = "contacts.read";

    public ServiceDbContext Db => db;

    public IServiceProvider Services => services;

    public IBizHost Host => host;

    public BizActor Actor => host.Actor;

    public DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    public IDocuments Documents => services.GetRequiredService<IDocuments>();

    public IDocumentEditor Editor => services.GetRequiredService<IDocumentEditor>();

    public IContactReader Contacts => services.GetRequiredService<IContactReader>();

    /// <summary>What an item costs a customer, price lists included (E-15), as on the line of an invoice.</summary>
    public ISalesPrices Prices => services.GetRequiredService<ISalesPrices>();

    public IItemReader Items => services.GetRequiredService<IItemReader>();

    public IPeopleReader People => services.GetRequiredService<IPeopleReader>();

    public IStockBooking Stock => services.GetRequiredService<IStockBooking>();

    public IStockReader Levels => services.GetRequiredService<IStockReader>();

    public INumbers Numbers => services.GetRequiredService<INumbers>();

    public ICustomFields Fields => services.GetRequiredService<ICustomFields>();

    /// <summary>The price of an hour without tax; null when nobody set one.</summary>
    public decimal? HourlyRate => settings.GetDecimal(ServiceModule.HourlyRateKey, 0m) is > 0m and var rate ? Rounding.Commercial(rate) : null;

    /// <summary>How many days before its day a maintenance is due.</summary>
    public int DueDays => settings.GetInt(ServiceModule.DueDaysKey, ServiceModule.DefaultDueDays);

    /// <summary>Whether due maintenances are planned by themselves.</summary>
    public bool AutoPlan => settings.GetBool(ServiceModule.AutoPlanKey);

    public Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    /// <summary>The last day a maintenance is due now.</summary>
    public async Task<DateOnly> DueUntilAsync(CancellationToken ct) => ServiceRules.DueUntil(await TodayAsync(ct), DueDays);

    public async Task<CompanyDto> CompanyAsync(CancellationToken ct) =>
        await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct) ?? throw NoCompany();

    /// <summary>Stops a call without a company or without one of <paramref name="rights"/>.</summary>
    public void Demand(params string[] rights)
    {
        if (Actor.CompanyId is null)
        {
            throw NoCompany();
        }

        foreach (var right in rights)
        {
            Actor.Demand(right);
        }
    }

    private static BizException NoCompany() => new("no_company", "kernel.Error.NoCompany");

    public static BizException NotFound() => new("not_found", "service.Error.NotFound");

    /// <summary>What the database says to an id that is there already, before anything else is checked: a form sent twice is no other mistake.</summary>
    public static BizException Taken() => new("id_taken", "kernel.Error.IdTaken") { Field = "Id" };

    /// <summary>A refusal at a field.</summary>
    public static BizException At(string field, string code, string textKey, params object[] args) => new(code, textKey, args) { Field = field };

    /// <summary>A text trimmed; null when empty.</summary>
    /// <exception cref="BizException"><c>too_long</c> at <paramref name="field"/>.</exception>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is { Length: var length } && length > max ? throw At(field, "too_long", "service.Error.TooLong", max) : clean;
    }

    /// <summary>Whether two texts say the same: a form sends the ends of lines its own way.</summary>
    public static bool SameText(string? one, string? other) => string.Equals(one?.ReplaceLineEndings("\n"), other?.ReplaceLineEndings("\n"), StringComparison.Ordinal);

    /// <summary>
    /// The used goods under the margin scheme among <paramref name="items"/>: their price is final and has its tax inside, a service order adds up prices without tax. They are sold with an
    /// invoice of their own, as at the till.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> MarginGoodsAsync(IReadOnlyCollection<Guid> items, CancellationToken ct)
    {
        var used = services.GetRequiredService<IUsedItemReader>();
        return items.Count == 0 || !used.Available ? [] : [.. (await used.FindManyAsync(items, ct)).Where(u => u.MarginScheme).Select(u => u.ItemAppId)];
    }

    public static Guid NewId(Guid? chosen) => chosen is { } id && id != Guid.Empty ? id : Guid.CreateVersion7();

    /// <summary>The names of <paramref name="persons"/> who are members of the company now.</summary>
    public async Task<IReadOnlyDictionary<long, string>> NamesAsync(IEnumerable<long> persons, CancellationToken ct)
    {
        var ids = persons.Distinct().ToList();
        return ids.Count == 0 ? new Dictionary<long, string>() : (await People.FindAsync(ids, ct)).ToDictionary(p => p.PersonId, p => p.Name);
    }

    /// <summary>The order, held until the running transaction ends. Whoever holds an installation as well takes the order first.</summary>
    /// <exception cref="BizException"><c>not_found</c>.</exception>
    public static async Task<ServiceOrder> HoldAsync(ServiceDbContext context, Guid order, CancellationToken ct) =>
        await context.ServiceOrder.FirstOrDefaultAsync(o => o.AppId == order, ct) is { } found && await context.LockAsync(found, ct) ? found : throw NotFound();

    /// <summary>The installation, held until the running transaction ends: whoever plans, finishes or takes up its maintenance decides after the one before.</summary>
    public static async Task<Asset?> HoldAssetAsync(ServiceDbContext context, long asset, CancellationToken ct) =>
        await context.Asset.FirstOrDefaultAsync(a => a.Id == asset, ct) is { } found && await context.LockAsync(found, ct) ? found : null;

    /// <summary>The customer of a record: one that is new has to be there, one nobody knows any more stays as it was.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>contact_not_found</c>.</exception>
    public async Task<(Guid? Id, string? Name)> ContactAsync(Guid? wanted, Guid? before, string? name, CancellationToken ct)
    {
        if (wanted is not { } contact)
        {
            return (null, null);
        }

        if (contact == before)
        {
            return (contact, (await Contacts.FindAsync(contact, ct))?.Name ?? name);
        }

        Actor.Demand(ReadContacts);
        return (contact, (await Contacts.FindAsync(contact, ct) ?? throw At("ContactId", "contact_not_found", "service.Error.ContactNotFound")).Name);
    }

    /// <summary>The checked custom fields as they are stored.</summary>
    /// <exception cref="ServiceFieldsException">One of them is wrong.</exception>
    public async Task<string?> CustomAsync(string record, IReadOnlyDictionary<string, string[]>? form, System.Text.Json.JsonElement? json, string? before, CancellationToken ct)
    {
        var values = await Fields.ValidateAsync(record, form ?? CustomFieldJson.Read(json), before, ct);
        return values.Succeeded ? values.Json : throw new ServiceFieldsException(values.Errors);
    }

    /// <summary>The open maintenance of an installation; null for none.</summary>
    public static Task<ServiceOrder?> OpenMaintenanceAsync(ServiceDbContext context, long asset, long? except, CancellationToken ct) =>
        Open(context.ServiceOrder).FirstOrDefaultAsync(o => o.AssetId == asset && o.Kind == ServiceOrderKind.Maintenance && o.Id != except, ct);

    /// <summary>The orders there is still something to do for.</summary>
    public static IQueryable<ServiceOrder> Open(IQueryable<ServiceOrder> orders) =>
        orders.Where(o => o.Status == ServiceOrderStatus.New || o.Status == ServiceOrderStatus.Scheduled || o.Status == ServiceOrderStatus.InProgress);

    public static BizException MaintenanceOpen(ServiceOrder open) => At(nameof(ServiceOrderInput.AssetId), "maintenance_open", "service.Error.MaintenanceOpen", open.Number);

    /// <summary>The order with its items as an event says it.</summary>
    public async Task<ServiceOrderEvent> EventAsync(ServiceOrder order, Guid? asset, IReadOnlyList<ServiceOrderItem> items, CancellationToken ct) => new()
    {
        Id = order.AppId,
        Number = order.Number,
        Name = order.Title,
        Kind = order.Kind,
        Priority = order.Priority,
        Status = order.Status,
        ContactId = order.ContactId,
        ContactName = order.ContactName,
        AssetId = asset,
        TechnicianId = order.TechnicianId,
        ScheduledDate = order.ScheduledDate,
        DoneDate = order.DoneDate,
        Hours = ServiceRules.Hours(items.Select(i => (i.Kind, i.Quantity))),
        Amount = ServiceRules.Amount(items.Select(i => (i.Quantity, i.UnitPrice))),
        Currency = (await CompanyAsync(ct)).Currency,
        InvoiceId = order.InvoiceId,
        Items = [.. items.Select(i => new ServiceOrderEventItem(i.AppId, i.Kind, i.Description, i.Quantity, i.UnitPrice, i.ItemId))],
    };
}

/// <summary>The custom fields of a record said no: every error by the key of its field (<c>cf.&lt;key&gt;</c> in a form).</summary>
public sealed class ServiceFieldsException : BizException
{
    /// <summary>The errors by the key of the field; the first one is the exception's own code, text and field.</summary>
    public ServiceFieldsException(IReadOnlyDictionary<string, CustomFieldError> errors)
        : base("invalid", First(errors).Value.TextKey, [.. First(errors).Value.Args])
    {
        Errors = errors;
        Field = "cf." + First(errors).Key;
    }

    /// <summary>The errors by the key of the field.</summary>
    public IReadOnlyDictionary<string, CustomFieldError> Errors { get; }

    private static KeyValuePair<string, CustomFieldError> First(IReadOnlyDictionary<string, CustomFieldError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return errors.First();
    }
}
