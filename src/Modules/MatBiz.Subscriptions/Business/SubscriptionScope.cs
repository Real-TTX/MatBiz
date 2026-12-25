using MatBill.Domain.Billing;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Subscriptions;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Subscriptions.Data;
using MatBiz.Subscriptions.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Subscriptions.Business;

/// <summary>What the services of the module share in one call: who acts, today in the company, the settings, the dates of a series and the invoice of a date.</summary>
internal sealed class SubscriptionScope(IServiceProvider services, SubscriptionsDbContext db, IBizHost host, ICompanyClock clock, IModuleSettings<SubscriptionsModule> settings)
{
    /// <summary>The right of the module contacts to read their names.</summary>
    public const string ReadContacts = "contacts.read";

    /// <summary>The right of the module invoicing to read invoices.</summary>
    public const string ReadInvoices = "invoicing.read";

    /// <summary>The right of the module invoicing to write invoices.</summary>
    public const string WriteInvoices = "invoicing.write";

    /// <summary>The right of the module invoicing to issue them.</summary>
    public const string IssueInvoices = "invoicing.issue";

    public SubscriptionsDbContext Db => db;

    public IServiceProvider Services => services;

    public BizActor Actor => host.Actor;

    public DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    public IDocuments Documents => services.GetRequiredService<IDocuments>();

    public IDocumentEditor Editor => services.GetRequiredService<IDocumentEditor>();

    public IContactReader Contacts => services.GetRequiredService<IContactReader>();

    public IModuleSettings<SubscriptionsModule> Settings => settings;

    public Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    public async Task<CompanyDto> CompanyAsync(CancellationToken ct) =>
        await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct) ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>The language of what the module writes for everybody (a run, a notification).</summary>
    public async Task<string> CompanyLanguageAsync(CancellationToken ct) => BizLanguages.Normalize((await CompanyAsync(ct)).Language);

    /// <summary>Stops a call without a company or without one of <paramref name="rights"/>.</summary>
    public void Demand(params string[] rights)
    {
        if (Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        foreach (var right in rights)
        {
            Actor.Demand(right);
        }
    }

    public static BizException NotFound() => new("not_found", "subscriptions.Error.NotFound");

    /// <summary>The subscription with its lines in their order.</summary>
    public static Task<Subscription?> LoadAsync(SubscriptionsDbContext context, Guid appId, CancellationToken ct) =>
        context.Subscription.Include(s => s.Lines.OrderBy(l => l.Position)).FirstOrDefaultAsync(s => s.AppId == appId, ct);

    // ------------------------------------------------------------------------------------------------------------- dates

    /// <summary>The first date of the series on or after <paramref name="from"/>; null when its end comes first.</summary>
    public static DateOnly? NextFrom(Subscription subscription, DateOnly from)
    {
        var next = Recurrence.OnOrAfter(subscription.StartDate, subscription.Interval, from);
        return subscription.EndDate is { } end && next > end ? null : next;
    }

    /// <summary>The last date that has its invoice; null for none.</summary>
    public static Task<DateOnly?> LastInvoicedAsync(SubscriptionsDbContext context, Subscription subscription, CancellationToken ct) =>
        subscription.Id == 0
            ? Task.FromResult<DateOnly?>(null)
            : context.SubscriptionRun.Where(r => r.SubscriptionId == subscription.Id && r.Status == SubscriptionRunStatus.Created).MaxAsync(r => (DateOnly?)r.ScheduledDate, ct);

    /// <summary>
    /// The next date from today: what was due before is not made up for (a start, the end of a pause, the module came on again), and a date that has its invoice
    /// never comes again, also when the clock went back.
    /// </summary>
    public static DateOnly? NextFromToday(Subscription subscription, DateOnly? lastInvoiced, DateOnly today) =>
        NextFrom(subscription, lastInvoiced is { } last && last >= today ? last.AddDays(1) : today);

    /// <summary>The next date after the series itself changed: one that is due and failed stays due, one that has its invoice never comes again.</summary>
    public static DateOnly? NextAfterChange(Subscription subscription, DateOnly? before, DateOnly? lastInvoiced, DateOnly today)
    {
        var from = before is { } due && due < today ? due : today;
        return NextFrom(subscription, lastInvoiced is { } last && last >= from ? last.AddDays(1) : from);
    }

    // ------------------------------------------------------------------------------------------------------------- the invoice of a date

    /// <summary>
    /// The invoice of <paramref name="date"/>: the customer as it is now (name, addresses, tax case, terms), the date as its date, the period of the series as its
    /// supply (always, for the rules of the e-invoice look at it), everything else from the template. The lines keep their ids, so a page finds them.
    /// </summary>
    public async Task<DocumentInput> InvoiceAsync(Subscription subscription, DateOnly date, CancellationToken ct)
    {
        const string type = InvoicingDocuments.Invoice;
        var input = await Editor.ApplyContactAsync(type, await Editor.NewAsync(type, ct: ct), subscription.ContactAppId, ct: ct);
        var (from, to) = Recurrence.Period(subscription.StartDate, subscription.Interval, date);
        var own = subscription.PaymentTermDays;
        return input with
        {
            DocumentDate = date,
            SupplyDate = from,
            SupplyDateTo = to,
            DueDate = null,
            Currency = subscription.Currency,
            PriceMode = subscription.PriceMode,
            TaxCase = subscription.TaxCase ?? input.TaxCase,
            ExemptionReason = subscription.TaxCase is null ? input.ExemptionReason : subscription.ExemptionReason,
            DiscountPercent = subscription.DiscountPercent,
            DiscountAmount = subscription.DiscountAmount,
            DiscountLabel = subscription.DiscountLabel,
            PaymentTermDays = own ?? input.PaymentTermDays,
            CashDiscountPercent = own is null ? input.CashDiscountPercent : subscription.CashDiscountPercent,
            CashDiscountDays = own is null ? input.CashDiscountDays : subscription.CashDiscountDays,
            Subject = SubjectOf(subscription, from, to, BizLanguages.Normalize(input.Language ?? (await CompanyAsync(ct)).Language)),
            IntroText = subscription.IntroText,
            ClosingText = subscription.ClosingText,
            Lines = [.. subscription.Lines.OrderBy(l => l.Position).Select(LineInput)],
        };
    }

    private static string? SubjectOf(Subscription subscription, DateOnly from, DateOnly to, string language)
    {
        if (!subscription.StatePeriod)
        {
            return subscription.Title;
        }

        var period = PeriodOf(from, to, language);
        return subscription.Title is { } title ? title + PeriodMark + period : period;
    }

    /// <summary>The subject of an invoice without the period a subscription wrote into it: the next invoice gets its own.</summary>
    public static string? WithoutPeriod(DocumentDto invoice)
    {
        if (invoice is not { Subject: { } subject, SupplyDate: { } from, SupplyDateTo: { } to })
        {
            return invoice.Subject;
        }

        foreach (var period in BizLanguages.Codes.Select(l => PeriodOf(from, to, l)))
        {
            if (subject == period)
            {
                return null;
            }

            if (subject.EndsWith(PeriodMark + period, StringComparison.Ordinal))
            {
                return subject[..^(PeriodMark.Length + period.Length)];
            }
        }

        return subject;
    }

    private const string PeriodMark = " \u00b7 ";

    private static string PeriodOf(DateOnly from, DateOnly to, string language) => Text.In(language, "subscriptions.Invoice.Period", Day(from, language), Day(to, language));

    public static DocumentLineInput LineInput(SubscriptionLine line) => new()
    {
        Id = line.AppId,
        Kind = line.Kind,
        ItemId = line.ItemAppId,
        ItemNumber = line.ItemNumber,
        Name = line.Name,
        Description = line.Description,
        Quantity = line.Quantity,
        Unit = line.Unit,
        UnitPrice = line.UnitPrice,
        DiscountPercent = line.DiscountPercent,
        TaxCase = line.TaxCase,
        RateClass = line.RateClass,
    };

    // ------------------------------------------------------------------------------------------------------------- what others see

    /// <summary>A day as the language writes it.</summary>
    public static string Day(DateOnly day, string language) => day.ToString("d", HomeClock.CultureOf(language));

    public static SubscriptionEvent EventOf(Subscription subscription) => new()
    {
        Id = subscription.AppId,
        Name = subscription.Name,
        ContactId = subscription.ContactAppId,
        Status = subscription.Status,
        NextRunDate = subscription.NextRunDate,
        EndDate = subscription.EndDate,
    };

    /// <summary>The names of the customers, for whoever may read them.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> contacts, CancellationToken ct) =>
        contacts.Count == 0 || !Actor.Has(ReadContacts)
            ? new Dictionary<Guid, string>()
            : (await Contacts.FindManyAsync([.. contacts.Distinct()], ct)).ToDictionary(c => c.AppId, c => c.Name);

    public async Task<List<SubscriptionDto>> ToDtosAsync(IReadOnlyCollection<Subscription> subscriptions, CancellationToken ct)
    {
        var names = await NamesAsync([.. subscriptions.Select(s => s.ContactAppId)], ct);
        return [.. subscriptions.Select(s => ToDto(s, names.GetValueOrDefault(s.ContactAppId)))];
    }

    private static SubscriptionDto ToDto(Subscription s, string? contact) => new()
    {
        Id = s.AppId,
        Revision = s.Revision,
        Name = s.Name,
        ContactId = s.ContactAppId,
        ContactName = contact,
        Interval = s.Interval,
        StartDate = s.StartDate,
        EndDate = s.EndDate,
        NextRunDate = s.NextRunDate,
        Status = s.Status,
        Started = s.StartedDate,
        AutoIssue = s.AutoIssue,
        AutoSend = s.AutoSend,
        StatePeriod = s.StatePeriod,
        PaymentTermDays = s.PaymentTermDays,
        CashDiscountPercent = s.CashDiscountPercent,
        CashDiscountDays = s.CashDiscountDays,
        Title = s.Title,
        IntroText = s.IntroText,
        ClosingText = s.ClosingText,
        SourceDocumentId = s.SourceDocumentAppId,
        ContractNumber = s.ContractNumber,
        MinimumTermMonths = s.MinimumTermMonths,
        RenewalMonths = s.RenewalMonths,
        NoticeDays = s.NoticeDays,
        CancelledOn = s.CancelledOn,
        Currency = s.Currency,
        PriceMode = s.PriceMode,
        TaxCase = s.TaxCase,
        ExemptionReason = s.ExemptionReason,
        DiscountPercent = s.DiscountPercent,
        DiscountAmount = s.DiscountAmount,
        DiscountLabel = s.DiscountLabel,
        NetAmount = s.NetAmount,
        GrossAmount = s.GrossAmount,
        MonthlyAmount = s.Status == SubscriptionStatus.Active ? RecurringRevenue.PerMonth(s.NetAmount, s.Interval) : 0m,
        CreatedCount = s.CreatedCount,
        LastRun = s.LastRunDate,
        LastError = s.LastError,
        FailedAttempts = s.FailedAttempts,
        RetryAfter = s.RetryAfterDate,
        Created = s.CreateDate,
        Updated = s.UpdateDate,
        Lines =
        [
            .. s.Lines.OrderBy(l => l.Position).Select(l => new SubscriptionLineDto
            {
                Id = l.AppId,
                Position = l.Position,
                Kind = l.Kind,
                ItemId = l.ItemAppId,
                ItemNumber = l.ItemNumber,
                Name = l.Name,
                Description = l.Description,
                Quantity = l.Quantity,
                Unit = l.Unit,
                UnitPrice = l.UnitPrice,
                DiscountPercent = l.DiscountPercent,
                TaxCase = l.TaxCase,
                RateClass = l.RateClass,
                Amount = l.Kind == DocumentLineKind.Text ? 0m : DocumentMath.LineAmount(l.Quantity, l.UnitPrice, l.DiscountPercent),
            }),
        ],
    };
}
