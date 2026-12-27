using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Payments;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Payments.Data;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Payments.Business;

/// <summary>
/// What the services of the module share in one call: who acts and what they may see, today in the company, the settings, dates that may be booked, the names of
/// the dunning levels and the blocks. The contracts of other modules are asked for when they are needed: which one answers depends on the company that acts.
/// </summary>
internal sealed class PaymentScope(IServiceProvider services, PaymentsDbContext db, IBizHost host, ICompanyClock clock, IModuleSettings<PaymentsModule> settings)
{
    /// <summary>The right of the module invoicing to read what invoices ask for; the items of this module say the same.</summary>
    public const string ReadInvoices = "invoicing.read";

    /// <summary>The right of the module contacts to read their names.</summary>
    public const string ReadContacts = "contacts.read";

    public PaymentsDbContext Db => db;

    public IBizHost Host => host;

    public BizActor Actor => host.Actor;

    public IInvoiceReader Invoices => services.GetRequiredService<IInvoiceReader>();

    public T Service<T>()
        where T : notnull => services.GetRequiredService<T>();

    /// <summary>Whether the one who acts may see invoices: their numbers and amounts, so the open items too.</summary>
    public bool SeesInvoices => Actor.Has(ReadInvoices);

    /// <summary>Whether the one who acts may see the names of contacts.</summary>
    public bool SeesContacts => Actor.Has(ReadContacts);

    /// <summary>Stops a call without a company.</summary>
    public long RequireCompany() => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>Stops a call without a company or without one of <paramref name="rights"/>.</summary>
    public void Demand(params string[] rights)
    {
        RequireCompany();
        foreach (var right in rights)
        {
            Actor.Demand(right);
        }
    }

    public Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    /// <summary>The days the company adds to the period of a cash discount.</summary>
    public int GraceDays => Math.Max(0, settings.GetInt(PaymentsModule.GraceDaysKey, 0));

    /// <summary>The interest a year in percent.</summary>
    public decimal InterestPercent => Math.Max(0m, settings.GetDecimal(PaymentsModule.InterestKey, 0m));

    /// <summary>What is open below this is not dunned.</summary>
    public decimal MinimumOpen => Math.Max(0m, settings.GetDecimal(PaymentsModule.MinimumKey, 0m));

    /// <summary>The day of a booking: <paramref name="date"/>, or today.</summary>
    /// <exception cref="BizException"><c>date_future</c>, <c>period_locked</c>.</exception>
    public async Task<DateOnly> BookingDayAsync(DateOnly? date, CancellationToken ct)
    {
        var today = await TodayAsync(ct);
        var day = date ?? today;
        if (day > today)
        {
            throw new BizException("date_future", "payments.Error.DateFuture") { Field = nameof(PaymentInput.Date) };
        }

        if (day.Year < 2000)
        {
            throw new BizException("invalid", "payments.Error.DateMissing") { Field = nameof(PaymentInput.Date) };
        }

        return await services.GetRequiredService<IPeriodLocks>().IsLockedAsync(day, ct) ? throw PeriodLocked(day) : day;
    }

    /// <summary>Keeps the month of <paramref name="day"/> open until the transaction that books ends (S-03): somebody may have closed it since <see cref="BookingDayAsync"/>.</summary>
    /// <exception cref="BizException"><c>period_locked</c>.</exception>
    public async Task HoldDayAsync(DateOnly day, CancellationToken ct)
    {
        if (!await services.GetRequiredService<IPeriodLocks>().HoldAsync(db, day, ct))
        {
            throw PeriodLocked(day);
        }
    }

    private BizException PeriodLocked(DateOnly day) => new(PeriodGuard.Locked, "payments.Error.PeriodLocked", PaymentText.Day(day, Actor.Language)) { Field = nameof(PaymentInput.Date) };

    /// <summary>The names of the dunning levels.</summary>
    public async Task<IReadOnlyDictionary<int, string>> LevelNamesAsync(CancellationToken ct) =>
        await db.DunningLevel.AsNoTracking().OrderBy(l => l.Level).ToDictionaryAsync(l => l.Level, l => l.Name, ct);

    /// <summary>The blocks that hold on <paramref name="day"/> for <paramref name="items"/>, by the id of the item; the item's own before that of its contact.</summary>
    public async Task<Dictionary<long, DunningBlockDto>> BlocksAsync(IReadOnlyCollection<OpenItem> items, DateOnly day, CancellationToken ct)
    {
        var ids = items.Select(i => i.Id).ToList();
        var contacts = items.Where(i => i.ContactAppId is not null).Select(i => i.ContactAppId!.Value).Distinct().ToList();
        var blocks = ids.Count == 0
            ? []
            : await db.DunningBlock.AsNoTracking()
                .Where(b => b.Until == null || b.Until >= day)
                .Where(b => (b.OpenItemId != null && ids.Contains(b.OpenItemId.Value)) || (b.ContactAppId != null && contacts.Contains(b.ContactAppId.Value)))
                .ToListAsync(ct);
        var found = new Dictionary<long, DunningBlockDto>();
        foreach (var item in items)
        {
            if ((blocks.FirstOrDefault(b => b.OpenItemId == item.Id) ?? blocks.FirstOrDefault(b => b.ContactAppId is not null && b.ContactAppId == item.ContactAppId)) is { } block)
            {
                found[item.Id] = new DunningBlockDto(block.Until, block.Reason, block.ContactAppId is not null);
            }
        }

        return found;
    }

    /// <summary>
    /// The items as other modules and the pages see them; without the right to read contacts their names are left out, unless <paramref name="everything"/> is
    /// asked for (a read contract: the caller checks its own rights).
    /// </summary>
    public async Task<List<OpenItemDto>> ToDtosAsync(IReadOnlyCollection<OpenItem> items, CancellationToken ct, bool everything = false)
    {
        if (items.Count == 0)
        {
            return [];
        }

        var today = await TodayAsync(ct);
        var names = items.Any(i => i.DunningLevel > 0) ? await LevelNamesAsync(ct) : new Dictionary<int, string>();
        var blocks = await BlocksAsync(items, today, ct);
        var contacts = everything || SeesContacts;
        return [.. items.Select(i => new OpenItemDto
        {
            Id = i.AppId,
            Revision = i.Revision,
            DocumentAppId = i.DocumentAppId,
            DocumentType = i.DocumentType,
            DocumentNumber = i.DocumentNumber,
            CounterOfAppId = i.CounterOfAppId,
            ContactAppId = i.ContactAppId,
            ContactNumber = contacts ? i.ContactNumber : null,
            ContactName = contacts ? i.ContactName : null,
            DocumentDate = i.DocumentDate,
            DueDate = i.DueDate,
            Currency = i.Currency,
            Amount = i.Amount,
            Paid = i.Paid,
            Discount = i.Discount,
            WrittenOff = i.WrittenOff,
            Offset = i.Offset,
            Credited = i.Credited - i.Rounding,
            Open = i.Open,
            State = SettlementRules.StateOf(i.Amount, i.Open),
            Cancelled = i.Cancelled,
            Overdue = i.Open > 0m && i.DueDate < today,
            DiscountPercent = i.DiscountPercent,
            DiscountUntil = i.DiscountUntil,
            DunningLevel = i.DunningLevel,
            DunningName = names.GetValueOrDefault(i.DunningLevel),
            LastDunningDate = i.LastDunningDate,
            Block = blocks.GetValueOrDefault(i.Id),
        })];
    }
}

/// <summary>Texts of a form: trimmed, checked, written for a person.</summary>
internal static class PaymentText
{
    /// <summary>A text trimmed; null when empty.</summary>
    /// <exception cref="BizException"><c>too_long</c> at <paramref name="field"/>.</exception>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is not null && clean.Length > max ? throw new BizException("too_long", "payments.Error.TooLong", max) { Field = field } : clean;
    }

    /// <summary>A text that has to be there.</summary>
    /// <exception cref="BizException"><c>required</c>, <c>too_long</c> at <paramref name="field"/>.</exception>
    public static string Required(string? text, int max, string field, string textKey) =>
        Clean(text, max, field) ?? throw new BizException("required", textKey) { Field = field };

    /// <summary>A day as the language writes it.</summary>
    public static string Day(DateOnly day, string language) => day.ToString("d", HomeClock.CultureOf(language));

    /// <summary>An amount of money as the language writes it.</summary>
    public static string Money(decimal amount, string currency, string language) => HomeClock.Money(amount, currency, HomeClock.CultureOf(language));
}

/// <summary>The amounts per tax case and rate in their <c>jsonb</c> columns.</summary>
internal static class TaxParts
{
    public static string Write(IReadOnlyList<TaxPart> parts) => JsonSerializer.Serialize(parts, BizJson.Options);

    public static IReadOnlyList<TaxPart> Read(string json) => JsonSerializer.Deserialize<List<TaxPart>>(json, BizJson.Options) ?? [];

    public static IReadOnlyList<TaxPart> Of(IEnumerable<TaxAmountDto> taxes) => [.. taxes.Select(t => new TaxPart(t.TaxCase, t.Percent, t.Net, t.Tax, t.Gross))];
}
