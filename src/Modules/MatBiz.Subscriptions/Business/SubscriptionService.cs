using MatBill.Domain.Billing;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Subscriptions;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Lists;
using MatBiz.Subscriptions.Data;
using MatBiz.Subscriptions.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Subscriptions.Business;

/// <summary>
/// The subscriptions: list, form, lines, start and pause, the contract behind them. What is saved here counts for the invoices that come; the invoices that are
/// there are documents of their own. The dates are made by <see cref="SubscriptionRunner"/>.
/// </summary>
public sealed class SubscriptionService
{
    /// <summary>The longest term of a contract in months.</summary>
    public const int MaxMonths = 120;

    /// <summary>The longest period of notice in days.</summary>
    public const int MaxNotice = 730;

    /// <summary>The most dates <see cref="UpcomingAsync"/> tells.</summary>
    public const int MaxUpcoming = 60;

    private readonly SubscriptionScope _scope;

    internal SubscriptionService(SubscriptionScope scope) => _scope = scope;

    private SubscriptionsDbContext Db => _scope.Db;

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>The list: its search, filters, sorts and columns, in the language of the one who acts.</summary>
    /// <param name="contact">The contact its filter names, if any.</param>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public ListDefinitionDto ListDefinition((Guid Id, string Name)? contact = null)
    {
        _scope.Actor.Demand(SubscriptionsModule.Read);
        return SubscriptionList.Definition(_scope.Actor.Language, contact);
    }

    /// <summary>A page of the subscriptions, the next date first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<SubscriptionDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Actor.Demand(SubscriptionsModule.Read);
        if (_scope.Actor.CompanyId is null)
        {
            return new PageResult<SubscriptionDto>([], 0, 0, 1, SubscriptionList.PageSize);
        }

        // a name is found through the contacts, for it is not kept here
        var named = !string.IsNullOrWhiteSpace(request.Search) && _scope.Actor.Has(SubscriptionScope.ReadContacts)
            ? (await _scope.Contacts.SearchAsync(request.Search, max: 100, ct: ct)).Select(c => c.AppId).ToList()
            : [];
        var spec = SubscriptionList.Spec(named, request.Filters.GetValueOrDefault(SubscriptionList.ContactFilter));
        var page = await ListRunner.RunAsync(Db.Subscription.AsNoTracking(), request, spec, s => s, ct);
        return new PageResult<SubscriptionDto>(await _scope.ToDtosAsync(page.Items, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>How many there are in each state, and what the active ones bring in a month without tax, per currency; of one contact when named.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<SubscriptionSummaryDto> SummaryAsync(Guid? contact = null, CancellationToken ct = default)
    {
        _scope.Actor.Demand(SubscriptionsModule.Read);
        if (_scope.Actor.CompanyId is null)
        {
            return new SubscriptionSummaryDto(0, 0, 0, 0, []);
        }

        var groups = await Db.Subscription.AsNoTracking().Where(s => contact == null || s.ContactAppId == contact)
            .GroupBy(s => new { s.Status, s.Currency, s.Interval })
            .Select(g => new { g.Key.Status, g.Key.Currency, g.Key.Interval, Count = g.Count(), Failed = g.Count(s => s.LastError != null && s.Status == SubscriptionStatus.Active), Net = g.Sum(s => s.NetAmount) })
            .ToListAsync(ct);
        int Count(SubscriptionStatus status) => groups.Where(g => g.Status == status).Sum(g => g.Count);
        return new SubscriptionSummaryDto(
            Count(SubscriptionStatus.Active),
            Count(SubscriptionStatus.Paused),
            Count(SubscriptionStatus.Ended),
            groups.Sum(g => g.Failed),
            [
                .. groups.Where(g => g.Status == SubscriptionStatus.Active).GroupBy(g => g.Currency, StringComparer.Ordinal)
                    .Select(g => new SubscriptionRevenueDto(g.Key, g.Sum(x => RecurringRevenue.PerMonth(x.Net, x.Interval))))
                    .OrderByDescending(r => r.PerMonth).ThenBy(r => r.Currency, StringComparer.Ordinal),
            ]);
    }

    /// <summary>A subscription with its lines; null when there is none in the company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<SubscriptionDto?> GetAsync(Guid appId, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Read);
        return await SubscriptionScope.LoadAsync(Db, appId, ct) is { } found ? (await _scope.ToDtosAsync([found], ct))[0] : null;
    }

    /// <summary>The next dates that make an invoice: of a paused one those it would have if it went on today.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<DateOnly>> UpcomingAsync(Guid appId, int count = 6, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Read);
        var found = await Db.Subscription.AsNoTracking().FirstOrDefaultAsync(s => s.AppId == appId, ct) ?? throw SubscriptionScope.NotFound();
        if (found.Status == SubscriptionStatus.Ended)
        {
            return [];
        }

        var first = found.Status == SubscriptionStatus.Active
            ? found.NextRunDate
            : SubscriptionScope.NextFrom(found, await _scope.TodayAsync(ct));
        return first is { } from ? Recurrence.Upcoming(found.AnchorDate, found.Interval, from, Math.Clamp(count, 1, MaxUpcoming), found.EndDate) : [];
    }

    /// <summary>
    /// The template as the draft of its next invoice, worked out and saved nowhere: the editor of a line shows it and works on it. Its id and revision are those
    /// of the subscription. Needs the right to write invoices. Null when there is none in the company.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c> (field <c>ContactId</c>) when the customer is gone.</exception>
    public async Task<DocumentDto?> TemplateAsync(Guid appId, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Read, SubscriptionScope.WriteInvoices);
        if (await SubscriptionScope.LoadAsync(Db, appId, ct) is not { } found)
        {
            return null;
        }

        var date = found.NextRunDate ?? SubscriptionScope.NextFrom(found, await _scope.TodayAsync(ct)) ?? found.StartDate;
        var input = await _scope.InvoiceAsync(found, date, ct) with { Id = found.AppId };
        var draft = await _scope.Documents.CalculateAsync(InvoicingDocuments.Invoice, input, ct);

        // the cases as they are stored here: the core may write the one all lines have to the invoice, and a page would lose it at its line
        var own = found.Lines.ToDictionary(l => l.AppId, l => l.TaxCase);
        return draft with
        {
            Id = found.AppId,
            Revision = found.Revision,
            TaxCase = input.TaxCase ?? draft.TaxCase,
            Lines = [.. draft.Lines.Select(l => l with { OwnTaxCase = own.GetValueOrDefault(l.Id) })],
        };
    }

    /// <summary>What a new subscription starts with where <paramref name="input"/> says nothing: today, issuing and sending as the settings of the module say.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<SubscriptionInput> WithDefaultsAsync(SubscriptionInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(SubscriptionsModule.Write);
        var issues = input.AutoIssue ?? IssuesByDefault;
        return input with { StartDate = input.StartDate ?? await _scope.TodayAsync(ct), AutoIssue = issues, AutoSend = input.AutoSend ?? SendsByDefault(issues) };
    }

    /// <summary>Nobody gets a subscription by default that does what the person itself may not.</summary>
    private bool IssuesByDefault => _scope.Settings.GetBool(SubscriptionsModule.AutoIssueKey) && _scope.Actor.Has(SubscriptionScope.IssueInvoices);

    private bool SendsByDefault(bool issues) => issues && _scope.Settings.GetBool(SubscriptionsModule.AutoSendKey);

    // ------------------------------------------------------------------------------------------------------------- writing

    /// <summary>
    /// Saves a subscription: the one <see cref="SubscriptionInput.Id"/> names, or a new one (which starts with <see cref="SubscriptionInput.Start"/>, else waits for
    /// <see cref="ResumeAsync"/>). The template counts for the invoices that come. Whoever lets it issue needs the right to issue invoices.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>; at its field <c>required</c>, <c>invalid</c>, <c>too_long</c>, <c>not_found</c> (contact), <c>no_lines</c>; <c>exemption_reason</c> while it runs and
    /// issues by itself; <c>subscription_ended</c>; whatever the document core refuses of the lines.
    /// </exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public Task<SubscriptionDto> SaveAsync(SubscriptionInput input, long? revision, CancellationToken ct = default) => SaveAsync(input, revision, linesFollow: false, ct);

    /// <summary>
    /// As <see cref="SaveAsync(SubscriptionInput, long?, CancellationToken)"/>, on the way to one of its lines: a line that needs the reason of a tax exemption does not stop it, for
    /// it may be the one that is corrected next.
    /// </summary>
    /// <exception cref="BizException">As <see cref="SaveAsync(SubscriptionInput, long?, CancellationToken)"/>.</exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public Task<SubscriptionDto> SaveForLineAsync(SubscriptionInput input, long? revision, CancellationToken ct = default) => SaveAsync(input, revision, linesFollow: true, ct);

    private async Task<SubscriptionDto> SaveAsync(SubscriptionInput input, long? revision, bool linesFollow, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(SubscriptionsModule.Write, SubscriptionScope.WriteInvoices);
        var known = input.Id is { } id && id != Guid.Empty ? await SubscriptionScope.LoadAsync(Db, id, ct) : null;
        if (known is not null)
        {
            return await ChangeAsync(known.AppId, revision, s => ApplyAsync(s, input, linesFollow, ct), ct);
        }

        var made = new Subscription { AppId = input.Id is { } wanted && wanted != Guid.Empty ? wanted : Guid.CreateVersion7(), Currency = (await _scope.CompanyAsync(ct)).Currency };
        if (input.SourceDocumentId is { } source)
        {
            // it goes on from that invoice, so its dates are counted from the date of that one
            var invoice = await SourceAsync(source, ct);
            (made.SourceDocumentAppId, made.SourceDate) = (invoice.Id, invoice.DocumentDate);
        }

        await ApplyAsync(made, input, linesFollow, ct);
        if (input.Start)
        {
            RequireLines(made);
            await StartAsync(made, ct);
        }

        Db.Add(made);
        Db.Publish(SubscriptionsEvents.Created, 1, SubscriptionScope.EventOf(made));
        await Db.SaveChangesAsync(ct);
        return (await _scope.ToDtosAsync([made], ct))[0];
    }

    /// <summary>One line added, changed, moved or removed, as the page of a line saves it.</summary>
    /// <exception cref="BizException">As <see cref="SaveAsync"/>; <c>not_found</c> (field <c>LineId</c>).</exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public async Task<SubscriptionDto> ChangeLineAsync(Guid appId, long? revision, LineChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        _scope.Demand(SubscriptionsModule.Write, SubscriptionScope.WriteInvoices);
        return await ChangeAsync(
            appId,
            revision,
            async subscription =>
            {
                DemandIssue(subscription.AutoIssue);
                var lines = subscription.Lines.OrderBy(l => l.Position).Select(SubscriptionScope.LineInput).ToList();
                int Place() => change.LineId is { } wanted && lines.FindIndex(l => l.Id == wanted) is var at and >= 0
                    ? at
                    : throw new BizException("not_found", "doc.Error.LineNotFound") { Field = nameof(LineChange.LineId) };
                DocumentLineInput Given() => change.Line ?? throw new BizException("invalid", "doc.Error.LineMissing") { Field = nameof(LineChange.Line) };
                switch (change.Kind)
                {
                    case LineChangeKind.Add:
                        lines.Insert(Math.Clamp(change.To ?? lines.Count, 0, lines.Count), Given());
                        break;
                    case LineChangeKind.Change:
                        lines[Place()] = Given() with { Id = change.LineId };
                        break;
                    case LineChangeKind.Move:
                        var line = lines[Place()];
                        lines.Remove(line);
                        lines.Insert(Math.Clamp(change.To ?? lines.Count, 0, lines.Count), line);
                        break;
                    case LineChangeKind.Remove:
                        lines.RemoveAt(Place());
                        break;
                }

                ApplyLines(subscription, lines);
                await WorkOutAsync(subscription, ct);
            },
            ct);
    }

    /// <summary>
    /// The input of a subscription that goes on from an issued invoice: customer, lines, texts, discount and terms, named after the customer and the first line, from
    /// the next date after the invoice, with the reason of a tax exemption whoever needs it. Nothing is saved.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>subscription_source</c>.</exception>
    public async Task<SubscriptionInput> PrepareFromInvoiceAsync(Guid documentAppId, FromInvoiceInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(SubscriptionsModule.Write, SubscriptionScope.WriteInvoices);
        var invoice = await SourceAsync(documentAppId, ct);

        // what is the customer's anyway is not frozen in the template: it follows the customer
        var agreed = await _scope.OfCustomerAsync(invoice.ContactId!.Value, ct);
        var ownTerms = (invoice.PaymentTermDays, invoice.CashDiscountPercent, invoice.CashDiscountDays) != (agreed.PaymentTermDays, agreed.CashDiscountPercent, agreed.CashDiscountDays);
        var ownCase = invoice.TaxCase is not null && invoice.TaxCase != agreed.TaxCase;
        var first = invoice.Lines.FirstOrDefault(l => l.Kind == DocumentLineKind.Item)?.Name;
        return new SubscriptionInput
        {
            Name = Cut(string.Join(": ", new[] { invoice.Contact?.Name, first }.Where(t => !string.IsNullOrWhiteSpace(t))), Subscription.NameLength),
            ContactId = invoice.ContactId,
            Interval = input.Interval,
            StartDate = input.StartDate ?? FirstDateAfter(invoice, input.Interval),
            SourceDocumentId = invoice.Id,
            PaymentTermDays = ownTerms ? invoice.PaymentTermDays : null,
            CashDiscountPercent = ownTerms ? invoice.CashDiscountPercent : 0m,
            CashDiscountDays = ownTerms ? invoice.CashDiscountDays : 0,
            Title = Cut(SubscriptionScope.WithoutPeriod(invoice), Subscription.TitleLength),
            IntroText = invoice.IntroText,
            ClosingText = invoice.ClosingText,
            Currency = invoice.Currency,
            PriceMode = invoice.PriceMode,
            TaxCase = ownCase ? invoice.TaxCase : null,
            ExemptionReason = invoice.ExemptionReason,
            DiscountPercent = invoice.DiscountPercent,
            DiscountAmount = invoice.DiscountAmount,
            DiscountLabel = invoice.DiscountLabel,
            Lines = [.. invoice.Lines.Select(l => DocumentInputs(l))],
        };

        static DocumentLineInput DocumentInputs(DocumentLineDto line) => new()
        {
            Kind = line.Kind,
            ItemId = line.ItemId,
            ItemNumber = line.ItemNumber,
            Name = line.Name,
            Description = line.Description,
            Quantity = line.Quantity,
            Unit = line.Unit,
            UnitPrice = line.UnitPrice,
            DiscountPercent = line.DiscountPercent,
            TaxCase = line.OwnTaxCase,
            RateClass = line.RateClass,
        };
    }

    /// <summary>The first date of a subscription that goes on from <paramref name="invoice"/>: the next one after its date.</summary>
    public static DateOnly FirstDateAfter(DocumentDto invoice, RecurrenceInterval interval)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return Recurrence.After(invoice.DocumentDate, interval, invoice.DocumentDate);
    }

    /// <summary>A subscription that goes on from an issued invoice (<see cref="PrepareFromInvoiceAsync"/>); it waits for its start.</summary>
    /// <exception cref="BizException">As <see cref="PrepareFromInvoiceAsync"/> and <see cref="SaveAsync"/>.</exception>
    public async Task<SubscriptionDto> FromInvoiceAsync(Guid documentAppId, FromInvoiceInput input, CancellationToken ct = default) =>
        await SaveAsync(await PrepareFromInvoiceAsync(documentAppId, input, ct), null, ct);

    /// <summary>Stops the invoices until <see cref="ResumeAsync"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>subscription_ended</c>.</exception>
    public Task<SubscriptionDto> PauseAsync(Guid appId, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Write);
        return ChangeAsync(
            appId,
            revision,
            subscription =>
            {
                subscription.Status = SubscriptionStatus.Paused;
                subscription.NextRunDate = null;
                Forget(subscription);
                return Task.CompletedTask;
            },
            ct);
    }

    /// <summary>Starts it, or goes on after a pause: with the next date from today, the dates in between are not made up for.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>no_lines</c>, <c>subscription_ended</c>, <c>subscription_no_dates</c>, <c>contact_locked</c>; <c>exemption_reason</c> (field
    /// <c>ExemptionReason</c>) while it issues by itself and the reason of the tax exemption is missing.
    /// </exception>
    public Task<SubscriptionDto> ResumeAsync(Guid appId, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Write);
        return ChangeAsync(
            appId,
            revision,
            async subscription =>
            {
                if (subscription.Status == SubscriptionStatus.Active)
                {
                    return;
                }

                DemandIssue(subscription.AutoIssue);
                RequireLines(subscription);
                SubscriptionScope.DemandUnlocked(await _scope.Contacts.FindAsync(subscription.ContactAppId, ct));
                await StartAsync(subscription, ct);
            },
            ct);
    }

    /// <summary>Ends it today, for good.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<SubscriptionDto> EndAsync(Guid appId, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Write);
        if (await Db.Subscription.AsNoTracking().AnyAsync(s => s.AppId == appId && s.Status == SubscriptionStatus.Ended, ct))
        {
            return (await GetOwnAsync(appId, ct))!;
        }

        var today = await _scope.TodayAsync(ct);
        return await ChangeAsync(
            appId,
            revision,
            subscription =>
            {
                subscription.EndDate = subscription.EndDate is { } end && end < today ? end : today < subscription.StartDate ? subscription.StartDate : today;
                End(subscription);
                return Task.CompletedTask;
            },
            ct);
    }

    /// <summary>
    /// The contract is cancelled: it ends at the earliest day its terms allow (<see cref="ContractTerm.EarliestEnd"/>), or at the end it has when that comes first.
    /// The dates until then still make their invoices.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>subscription_ended</c>; <c>invalid</c> (field <c>CancelledOn</c>).</exception>
    public async Task<SubscriptionDto> CancelContractAsync(Guid appId, DateOnly? cancelledOn = null, long? revision = null, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Write);
        var today = await _scope.TodayAsync(ct);
        var day = Received(cancelledOn, today);
        return await ChangeAsync(
            appId,
            revision,
            async subscription =>
            {
                var earliest = EndIfCancelled(subscription, day);
                subscription.CancelledOn = day;
                subscription.EndDate = subscription.EndDate is { } end && end < earliest ? end : earliest;
                await RescheduleAsync(subscription, ct);
            },
            ct);
    }

    /// <summary>When the contract would end if it was cancelled on <paramref name="cancelledOn"/> (today when null); nothing is saved.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>; <c>invalid</c> (field <c>CancelledOn</c>).</exception>
    public async Task<DateOnly> EarliestEndAsync(Guid appId, DateOnly? cancelledOn = null, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Read);
        var found = await Db.Subscription.AsNoTracking().FirstOrDefaultAsync(s => s.AppId == appId, ct) ?? throw SubscriptionScope.NotFound();
        var earliest = EndIfCancelled(found, Received(cancelledOn, await _scope.TodayAsync(ct)));
        return found.EndDate is { } end && end < earliest ? end : earliest;
    }

    /// <summary>
    /// The first day of the last period and <paramref name="end"/>, when a contract that ends then leaves a shortened one: its invoice stays a draft. Null when the last
    /// period is a whole one.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<(DateOnly From, DateOnly To)?> ShortenedByAsync(Guid appId, DateOnly end, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Read);
        var found = await Db.Subscription.AsNoTracking().FirstOrDefaultAsync(s => s.AppId == appId, ct) ?? throw SubscriptionScope.NotFound();
        if (found.NextRunDate is not { } next || next > end)
        {
            return null;
        }

        // the last date on or before the end
        var last = next;
        while (Recurrence.After(found.AnchorDate, found.Interval, last) is var after && after <= end)
        {
            last = after;
        }

        found.EndDate = end;
        return SubscriptionScope.PeriodOf(found, last) is { Shortened: true } period ? (period.From, period.To) : null;
    }

    /// <summary>Deletes one that made no invoice; one that did is ended instead.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>subscription_used</c>.</exception>
    /// <exception cref="BizConflictException">It has another revision.</exception>
    public async Task DeleteAsync(Guid appId, long? revision, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Write);
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var found = await SubscriptionScope.LoadAsync(Db, appId, ct);
        if (found is null || !await Db.LockAsync(found, ct))
        {
            throw SubscriptionScope.NotFound();
        }

        Db.ExpectRevision(found, revision);
        if (found.InvoicedTo is not null)
        {
            throw new BizException("subscription_used", "subscriptions.Error.Used");
        }

        Db.RemoveRange(found.Lines);
        Db.Remove(found);
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- steps

    /// <summary>
    /// One change of a subscription that is not over, on its row alone: whoever runs it at this moment is waited for, and the next run sees the change. A refused
    /// change leaves nothing behind.
    /// </summary>
    private async Task<SubscriptionDto> ChangeAsync(Guid appId, long? revision, Func<Subscription, Task> change, CancellationToken ct)
    {
        try
        {
            Db.ChangeTracker.Clear();
            await using var transaction = await Db.Database.BeginTransactionAsync(ct);
            var held = await Db.Subscription.FirstOrDefaultAsync(s => s.AppId == appId, ct);
            if (held is null || !await Db.LockAsync(held, ct))
            {
                throw SubscriptionScope.NotFound();
            }

            Db.ExpectRevision(held, revision);
            if (held.Status == SubscriptionStatus.Ended)
            {
                throw new BizException("subscription_ended", "subscriptions.Error.Ended");
            }

            // the lines only now: those read before the row was held may be old
            await Db.SubscriptionLine.Where(l => l.SubscriptionId == held.Id).OrderBy(l => l.Position).LoadAsync(ct);
            await change(held);
            if (held.Status == SubscriptionStatus.Active)
            {
                RequireLines(held);
            }

            if (Db.ChangeTracker.HasChanges())
            {
                // a change of a line is a change of the subscription: an old revision of another page is a conflict
                Db.Entry(held).Property(nameof(BizEntity.UpdateDate)).IsModified = true;
                Db.Publish(held.Status == SubscriptionStatus.Ended ? SubscriptionsEvents.Ended : SubscriptionsEvents.Updated, 1, SubscriptionScope.EventOf(held));
                await Db.SaveChangesAsync(ct);
            }

            await transaction.CommitAsync(ct);
            return (await _scope.ToDtosAsync([held], ct))[0];
        }
        catch
        {
            Db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<SubscriptionDto?> GetOwnAsync(Guid appId, CancellationToken ct) =>
        await SubscriptionScope.LoadAsync(Db, appId, ct) is { } found ? (await _scope.ToDtosAsync([found], ct))[0] : null;

    private async Task ApplyAsync(Subscription subscription, SubscriptionInput input, bool linesFollow, CancellationToken ct)
    {
        var isNew = subscription.Id == 0;
        var today = await _scope.TodayAsync(ct);
        if (input.ContactId is not { } contact || contact == Guid.Empty)
        {
            throw new BizException("required", "subscriptions.Error.ContactRequired") { Field = nameof(SubscriptionInput.ContactId) };
        }

        var customer = await _scope.Contacts.FindAsync(contact, ct)
            ?? throw new BizException("not_found", "doc.Error.ContactNotFound") { Field = nameof(SubscriptionInput.ContactId) };
        if (contact != subscription.ContactAppId)
        {
            SubscriptionScope.DemandUnlocked(customer);
        }

        var (customerBefore, caseBefore) = (subscription.ContactAppId, subscription.TaxCase);
        subscription.ContactAppId = contact;
        Require(Enum.IsDefined(input.Interval), nameof(SubscriptionInput.Interval), "subscriptions.Error.Interval");
        subscription.Interval = input.Interval;
        subscription.StartDate = Within(input.StartDate ?? (isNew ? today : subscription.StartDate), nameof(SubscriptionInput.StartDate));
        subscription.EndDate = input.EndDate is { } end ? Within(end, nameof(SubscriptionInput.EndDate)) : null;
        Require(subscription.EndDate is null || subscription.EndDate >= subscription.StartDate, nameof(SubscriptionInput.EndDate), "subscriptions.Error.EndBeforeStart");
        if (subscription.EndDate is null)
        {
            // without an end the notice is taken back
            subscription.CancelledOn = null;
        }

        subscription.AutoIssue = input.AutoIssue ?? (isNew ? IssuesByDefault : subscription.AutoIssue);
        subscription.AutoSend = input.AutoSend ?? (isNew ? SendsByDefault(subscription.AutoIssue) : subscription.AutoSend);
        Require(!subscription.AutoSend || subscription.AutoIssue, nameof(SubscriptionInput.AutoSend), "subscriptions.Error.SendNeedsIssue");
        DemandIssue(subscription.AutoIssue);

        subscription.StatePeriod = input.StatePeriod;
        Require(input.PaymentTermDays is null or (>= 0 and <= 3650), nameof(SubscriptionInput.PaymentTermDays), "doc.Error.Days");
        Require(input.CashDiscountPercent is >= 0m and <= 100m, nameof(SubscriptionInput.CashDiscountPercent), "doc.Error.Percent");
        Require(input.CashDiscountDays is >= 0 and <= 3650, nameof(SubscriptionInput.CashDiscountDays), "doc.Error.Days");
        subscription.PaymentTermDays = input.PaymentTermDays;
        subscription.CashDiscountPercent = input.PaymentTermDays is null ? 0m : input.CashDiscountPercent;
        subscription.CashDiscountDays = input.PaymentTermDays is null ? 0 : input.CashDiscountDays;
        subscription.Title = Clean(input.Title, Subscription.TitleLength, nameof(SubscriptionInput.Title));
        subscription.IntroText = Clean(input.IntroText, Subscription.TextLength, nameof(SubscriptionInput.IntroText));
        subscription.ClosingText = Clean(input.ClosingText, Subscription.TextLength, nameof(SubscriptionInput.ClosingText));

        subscription.ContractNumber = Clean(input.ContractNumber, Subscription.ContractNumberLength, nameof(SubscriptionInput.ContractNumber));
        Require(input.MinimumTermMonths is >= 0 and <= MaxMonths, nameof(SubscriptionInput.MinimumTermMonths), "subscriptions.Error.Months", MaxMonths);
        Require(input.RenewalMonths is >= 0 and <= MaxMonths, nameof(SubscriptionInput.RenewalMonths), "subscriptions.Error.Months", MaxMonths);
        Require(input.NoticeDays is >= 0 and <= MaxNotice, nameof(SubscriptionInput.NoticeDays), "subscriptions.Error.Notice", MaxNotice);
        (subscription.MinimumTermMonths, subscription.RenewalMonths, subscription.NoticeDays) = (input.MinimumTermMonths, input.RenewalMonths, input.NoticeDays);

        subscription.Currency = Clean(input.Currency, 3, nameof(SubscriptionInput.Currency))?.ToUpperInvariant() ?? subscription.Currency;
        Require(Enum.IsDefined(input.PriceMode), nameof(SubscriptionInput.PriceMode), "subscriptions.Error.Interval");
        subscription.PriceMode = input.PriceMode;
        subscription.TaxCase = Clean(input.TaxCase, SubscriptionLine.KeyLength, nameof(SubscriptionInput.TaxCase));
        subscription.ExemptionReason = Clean(input.ExemptionReason, 1000, nameof(SubscriptionInput.ExemptionReason));
        subscription.DiscountPercent = input.DiscountPercent is { } percent && percent != 0m ? Rounding.Commercial(percent) : null;
        subscription.DiscountAmount = input.DiscountAmount is { } amount && amount != 0m ? Rounding.Commercial(amount) : null;
        subscription.DiscountLabel = Clean(input.DiscountLabel, Subscription.TitleLength, nameof(SubscriptionInput.DiscountLabel));

        ApplyLines(subscription, input.Lines ?? []);
        if (!isNew && customerBefore != contact)
        {
            await FollowCustomerAsync(subscription, customerBefore, caseBefore, ct);
        }

        var name = Clean(input.Name, Subscription.NameLength, nameof(SubscriptionInput.Name));
        if (name is not null || string.IsNullOrEmpty(subscription.Name))
        {
            subscription.Name = name ?? NameOf(customer.Name, subscription);
        }

        await RescheduleAsync(subscription, ct);
        var worked = await WorkOutAsync(subscription, ct);
        if (subscription.Status == SubscriptionStatus.Active && (!linesFollow || await _scope.NeedsReasonAsync(worked.TaxCase, ct)))
        {
            DemandReason(subscription, worked);
        }
    }

    /// <summary>
    /// The own tax cases of the lines for another customer than <paramref name="before"/>: one proposed for goods or a service goes along, one a person chose stays.
    /// Of a customer who is gone nobody knows what was proposed, so the lines stay as they are.
    /// </summary>
    private async Task FollowCustomerAsync(Subscription subscription, Guid before, string? caseBefore, CancellationToken ct)
    {
        if (await _scope.Contacts.SnapshotAsync(before, ct: ct) is null)
        {
            return;
        }

        var (old, now) = (await _scope.OfCustomerAsync(before, ct), await _scope.OfCustomerAsync(subscription.ContactAppId, ct));
        var lines = subscription.Lines.OrderBy(l => l.Position).ToList();
        var moved = await _scope.Editor.MoveTaxCasesAsync(
            InvoicingDocuments.Invoice,
            old with { TaxCase = caseBefore is null && subscription.TaxCase is null ? old.TaxCase : null },
            now with { TaxCase = subscription.TaxCase ?? now.TaxCase, Lines = [.. lines.Select(SubscriptionScope.LineInput)] },
            ct);
        foreach (var (line, given) in lines.Zip(moved.Lines))
        {
            line.TaxCase = given.TaxCase;
        }
    }

    /// <summary>Nobody looks at an invoice that is issued by itself: the reason of a tax exemption, without which every one of them would fail, is asked for before.</summary>
    /// <exception cref="BizException"><c>exemption_reason</c> (field <c>ExemptionReason</c>).</exception>
    private static void DemandReason(Subscription subscription, DocumentDto worked)
    {
        if (subscription.AutoIssue && worked.Problems.Any(p => p.Code == TaxProblems.ExemptionReasonMissing))
        {
            throw new BizException("exemption_reason", "doc.Problem." + TaxProblems.ExemptionReasonMissing) { Field = nameof(SubscriptionInput.ExemptionReason) };
        }
    }

    private static string NameOf(string customer, Subscription subscription)
    {
        var first = subscription.Lines.OrderBy(l => l.Position).FirstOrDefault(l => l.Kind == DocumentLineKind.Item && l.Name.Length > 0)?.Name ?? subscription.Title;
        return Cut(first is null ? customer : customer + ": " + first, Subscription.NameLength)!;
    }

    private void ApplyLines(Subscription subscription, IReadOnlyList<DocumentLineInput> lines)
    {
        var existing = subscription.Lines.ToDictionary(l => l.AppId);
        var position = 0;
        foreach (var given in lines)
        {
            var line = given.Id is { } id && existing.Remove(id, out var found) ? found : null;
            if (line is null)
            {
                line = new SubscriptionLine { AppId = Guid.CreateVersion7(), Subscription = subscription };
                subscription.Lines.Add(line);
            }

            var text = given.Kind == DocumentLineKind.Text;
            line.Position = ++position;
            line.Kind = given.Kind;
            line.ItemAppId = text ? null : given.ItemId;
            line.ItemNumber = text ? null : Clean(given.ItemNumber, SubscriptionLine.NumberLength, "Lines.ItemNumber");
            line.Name = Clean(given.Name, SubscriptionLine.NameLength, "Lines.Name") ?? string.Empty;
            line.Description = Clean(given.Description, Subscription.TextLength, "Lines.Description");
            line.Unit = text ? null : Clean(given.Unit, SubscriptionLine.UnitLength, "Lines.Unit");

            // the core checks the numbers when it works the template out, before anything is saved
            line.Quantity = text ? 0m : given.Quantity;
            line.UnitPrice = text ? 0m : given.UnitPrice;
            line.DiscountPercent = text ? 0m : given.DiscountPercent;
            line.TaxCase = text ? null : Clean(given.TaxCase, SubscriptionLine.KeyLength, "Lines.TaxCase");
            line.RateClass = text ? null : Clean(given.RateClass, SubscriptionLine.KeyLength, "Lines.RateClass");
        }

        foreach (var gone in existing.Values)
        {
            subscription.Lines.Remove(gone);
            if (Db.Entry(gone).State != EntityState.Detached)
            {
                Db.Remove(gone);
            }
        }
    }

    /// <summary>What the next invoice would ask for, by the document core: it also refuses what no document takes.</summary>
    /// <returns>The invoice as it would be.</returns>
    private async Task<DocumentDto> WorkOutAsync(Subscription subscription, CancellationToken ct)
    {
        var date = subscription.NextRunDate ?? SubscriptionScope.NextFrom(subscription, await _scope.TodayAsync(ct)) ?? subscription.StartDate;
        var input = await _scope.InvoiceAsync(subscription, date, ct);
        var worked = await _scope.Documents.CalculateAsync(InvoicingDocuments.Invoice, input, ct);
        foreach (var line in subscription.Lines)
        {
            // stored as a document stores it
            line.Quantity = Rounding.Commercial(line.Quantity, 3);
            line.UnitPrice = Rounding.Commercial(line.UnitPrice, 4);
            line.DiscountPercent = Rounding.Commercial(line.DiscountPercent);
        }

        (subscription.NetAmount, subscription.GrossAmount) = (worked.Totals.Net, worked.Totals.Gross);
        return worked;
    }

    /// <summary>
    /// The day the dates are counted from, and the next date, after a change of the series; one whose dates stayed as they were keeps what it has. What has its invoice
    /// gets none again, and no day is left out (<see cref="SeriesAnchor.Change"/>); a new first date changes nothing once there is an invoice.
    /// </summary>
    private async Task RescheduleAsync(Subscription subscription, CancellationToken ct)
    {
        if (subscription.Id == 0)
        {
            Begin(subscription);
            return;
        }

        var entry = Db.Entry(subscription);
        var (start, interval) = (entry.Property(s => s.StartDate).IsModified, entry.Property(s => s.Interval).IsModified);
        if (!start && !interval && !entry.Property(s => s.EndDate).IsModified)
        {
            return;
        }

        var today = await _scope.TodayAsync(ct);
        var from = subscription.NextRunDate is { } due && due < today ? due : today;
        var open = subscription.InvoicedTo?.AddDays(1);
        if (open is null && start)
        {
            Begin(subscription);
        }
        else if (interval || (open > subscription.AnchorDate && !SeriesAnchor.Has(subscription.AnchorDate, subscription.Interval, open.Value)))
        {
            // another interval, or the last period was a shortened one and the contract goes on after all
            var changed = SeriesAnchor.Change(
                new SeriesDates(subscription.AnchorDate, subscription.AnchorDay, subscription.NextRunDate),
                open ?? subscription.StartDate,
                open is null ? AnchorOf(subscription) : null,
                entry.Property(s => s.Interval).OriginalValue,
                subscription.Interval,
                today);
            (subscription.AnchorDate, subscription.AnchorDay) = (changed.Anchor, changed.Day);
            from = changed.Next ?? from;
        }

        if (subscription.Status != SubscriptionStatus.Active)
        {
            return;
        }

        var next = SubscriptionScope.NextFrom(subscription, from);
        if (next != subscription.NextRunDate)
        {
            subscription.NextRunDate = next;
            Forget(subscription);
        }
    }

    /// <summary>
    /// The day the dates of one without an invoice are counted from: its first date, or the date of the invoice it goes on from as long as the first date is one of
    /// that series (after 31 January come 28 February and 31 March).
    /// </summary>
    private static DateOnly AnchorOf(Subscription subscription) =>
        subscription.SourceDate is { } source && SeriesAnchor.Has(source, subscription.Interval, subscription.StartDate) ? source : subscription.StartDate;

    /// <summary>The dates of one without an invoice begin anew.</summary>
    private static void Begin(Subscription subscription)
    {
        subscription.AnchorDate = AnchorOf(subscription);
        subscription.AnchorDay = subscription.AnchorDate.Day;
    }

    /// <summary>It runs from today: what was due before is not made up for.</summary>
    private async Task StartAsync(Subscription subscription, CancellationToken ct)
    {
        subscription.Status = SubscriptionStatus.Active;
        subscription.StartedDate ??= _scope.Now;
        subscription.NextRunDate = SubscriptionScope.NextFrom(subscription, await _scope.TodayAsync(ct))
            ?? throw new BizException("subscription_no_dates", "subscriptions.Error.NoDates") { Field = nameof(SubscriptionInput.EndDate) };
        Forget(subscription);

        if (subscription.AutoIssue && _scope.Actor.Has(SubscriptionScope.WriteInvoices))
        {
            DemandReason(subscription, await WorkOutAsync(subscription, ct));
        }
    }

    /// <summary>Over, for good.</summary>
    internal static void End(Subscription subscription)
    {
        subscription.Status = SubscriptionStatus.Ended;
        subscription.NextRunDate = null;
        Forget(subscription);
    }

    /// <summary>A failure belongs to its date: with another one, or none, it is forgotten.</summary>
    internal static void Forget(Subscription subscription)
    {
        subscription.LastError = null;
        subscription.FailedAttempts = 0;
        subscription.RetryAfterDate = null;
    }

    /// <summary>The day a notice came in: today when nothing is said, never one to come.</summary>
    private static DateOnly Received(DateOnly? cancelledOn, DateOnly today) => Within(cancelledOn ?? today, nameof(CancelContractInput.CancelledOn)) is var day && day <= today
        ? day
        : throw new BizException("invalid", "subscriptions.Error.CancelledInFuture") { Field = nameof(CancelContractInput.CancelledOn) };

    private static DateOnly EndIfCancelled(Subscription subscription, DateOnly day) =>
        ContractTerm.EarliestEnd(subscription.StartDate, subscription.MinimumTermMonths, subscription.RenewalMonths, subscription.NoticeDays, day);

    private async Task<DocumentDto> SourceAsync(Guid documentAppId, CancellationToken ct)
    {
        var invoice = await _scope.Documents.GetAsync(documentAppId, ct);
        return invoice switch
        {
            null => throw new BizException("not_found", "doc.Error.NotFound") { Field = nameof(SubscriptionInput.SourceDocumentId) },
            _ when !CanGoOn(invoice) => throw new BizException("subscription_source", "subscriptions.Error.Source") { Field = nameof(SubscriptionInput.SourceDocumentId) },
            _ => invoice,
        };
    }

    /// <summary>Whether a subscription can go on from <paramref name="invoice"/>: an issued invoice of a contact that was not cancelled.</summary>
    internal static bool CanGoOn(DocumentDto invoice) =>
        invoice is { TypeId: InvoicingDocuments.Invoice, Kind: DocumentKind.Regular, IssuedAt: not null, ContactId: not null } && invoice.Phase != DocumentPhase.Cancelled;

    private void DemandIssue(bool issues)
    {
        if (issues)
        {
            _scope.Demand(SubscriptionScope.IssueInvoices);
        }
    }

    private static void RequireLines(Subscription subscription) =>
        Require(subscription.Lines.Any(l => l.Kind == DocumentLineKind.Item), nameof(SubscriptionInput.Lines), "subscriptions.Error.NoLines", "no_lines");

    private static DateOnly Within(DateOnly day, string field) =>
        day.Year is >= 2000 and <= 2100 ? day : throw new BizException("invalid", "subscriptions.Error.Date") { Field = field };

    private static void Require(bool holds, string field, string textKey, int limit)
    {
        if (!holds)
        {
            throw new BizException("invalid", textKey, limit) { Field = field };
        }
    }

    private static void Require(bool holds, string field, string textKey, string code = "invalid")
    {
        if (!holds)
        {
            throw new BizException(code, textKey) { Field = field };
        }
    }

    private static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is not null && clean.Length > max ? throw new BizException("too_long", "doc.Error.TooLong", max) { Field = field } : clean;
    }

    private static string? Cut(string? text, int max) => string.IsNullOrWhiteSpace(text) ? null : text.Length <= max ? text : text[..max];
}
