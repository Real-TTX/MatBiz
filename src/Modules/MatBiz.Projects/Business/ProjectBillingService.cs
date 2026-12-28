using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Projects;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Projects;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Projects.Data;
using MatBiz.Projects.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Projects.Business;

/// <summary>
/// Makes invoice drafts of the billable hours of a project (E-05). The draft, the run and the mark at every hour are one transaction on the held row of the project, so an
/// hour is on one invoice at most, whoever clicks how often. A project has one draft at a time: asked again, it answers with that one. When the draft is deleted or its
/// invoice cancelled, the hours are free again; what counts is always how the document stands, never the order the news of it comes in.
/// </summary>
public sealed class ProjectBillingService
{
    /// <summary>The unit of every line: what is counted are hours, whatever the service is sold in otherwise.</summary>
    private const string UnitKey = "projects.Invoice.Unit";

    private readonly ProjectScope _scope;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal ProjectBillingService(ProjectScope scope) => _scope = scope;

    private ProjectsDbContext Db => _scope.Db;

    /// <summary>Whether the module invoicing is on.</summary>
    public bool IsAvailable => _scope.Invoices.Available;

    /// <summary>Whether the one who acts may bill hours: with the right for it, and with invoices to write.</summary>
    public bool MayBill => _scope.Invoices.Available && _scope.Actor.Has(ProjectsModule.Bill) && _scope.Actor.Has(ProjectScope.WriteInvoices) && _scope.Actor.Has(ProjectScope.ReadInvoices);

    /// <summary>How hours become lines when nobody says it.</summary>
    public TimeGrouping DefaultGrouping => _scope.Grouping;

    // ------------------------------------------------------------------------------------------------------------- what would be billed

    /// <summary>What a run would bill now; it changes nothing.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>module_off</c>, <c>not_found</c>, <c>end_before_start</c>.</exception>
    public async Task<BillingPreviewDto> PreviewAsync(Guid projectId, BillingInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        DemandBilling();
        Check(input);
        var project = await Db.Project.AsNoTracking().FirstOrDefaultAsync(p => p.AppId == projectId, ct) ?? throw ProjectScope.NotFound();
        var grouping = input.Grouping ?? _scope.Grouping;
        var (draft, freed) = await StandingAsync(project, ct);
        var times = await BillableAsync(await OpenAsync(Db.TimeEntry.AsNoTracking(), project, input, freed, ct), ct);
        var rate = _scope.RateOf(project);
        var item = await ItemAsync(project, ct);
        var lines = Lines(times, grouping, rate ?? 0m, item, await LanguageAsync(project, ct));
        var period = TimeBilling.Period(times);
        var other = draft is null ? await OtherInvoiceAsync(Db.BillingRun.AsNoTracking(), project, times, freed, ct) : null;
        return new BillingPreviewDto
        {
            ProjectId = project.AppId,
            Grouping = grouping,
            From = period?.From,
            To = period?.To,
            Hours = times.Sum(t => t.Hours),
            Rate = rate,
            Amount = lines.Sum(l => l.Amount),
            Currency = (await _scope.CompanyAsync(ct)).Currency,
            Lines = lines,
            DraftId = draft,
            OtherInvoiceId = other?.Id,
            OtherInvoiceNumber = other?.Number,
        };
    }

    /// <summary>
    /// The invoice (else the draft) that names the project although none of its runs made it, while <paramref name="times"/> are from days that stood on an invoice before: a copy of
    /// the cancelled one says the same hours, and the project cannot know. It is found by its reference, the number of the project or what the cancelled invoice had there. Without
    /// such days nobody is asked: an invoice for something else may name the project as often as it likes.
    /// </summary>
    private async Task<(Guid Id, string? Number)?> OtherInvoiceAsync(IQueryable<BillingRun> runs, Project project, List<BillableTime> times, List<long> freed, CancellationToken ct)
    {
        if (TimeBilling.Period(times) is not var (from, to))
        {
            return null;
        }

        var all = await runs.Where(r => r.ProjectId == project.Id).Select(r => new { r.Id, r.Status, r.FromDate, r.ToDate, r.DocumentAppId }).ToListAsync(ct);
        var before = all.Where(r => (r.Status == BillingRunStatus.Discarded || freed.Contains(r.Id)) && r.FromDate <= to && r.ToDate >= from).ToList();
        if (before.Count == 0)
        {
            return null;
        }

        // a deleted draft is gone and says nothing any more
        var named = new HashSet<(string Reference, Guid? Contact)> { (project.Number, null) };
        foreach (var run in before)
        {
            if (await _scope.Documents.GetAsync(run.DocumentAppId, ct) is { Reference: { Length: > 0 } reference, ContactId: { } contact } && reference != project.Number)
            {
                named.Add((reference, contact));
            }
        }

        var own = all.Select(r => r.DocumentAppId).ToHashSet();
        foreach (var phase in new[] { DocumentPhase.Issued, DocumentPhase.Draft })
        {
            foreach (var (reference, contact) in named)
            {
                for (var page = 1; ; page++)
                {
                    var query = new DocumentQuery(InvoicingDocuments.Invoice, Phase: phase, ContactId: contact, Page: new PageQuery(page, PageQuery.MaxPageSize)) { Reference = reference, Kind = DocumentKind.Regular };
                    var found = await _scope.Documents.ListAsync(query, ct);
                    if (found.Items.FirstOrDefault(d => !own.Contains(d.Id)) is { } other)
                    {
                        return (other.Id, phase == DocumentPhase.Draft ? null : other.Number);
                    }

                    if (found.Items.Count < PageQuery.MaxPageSize)
                    {
                        break;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// How the invoices of a project really stand: the draft that is there, and the runs whose invoice is gone or taken back while the news of it is still on its way. Billing would
    /// free their hours first, so the look at it counts them too.
    /// </summary>
    private async Task<(Guid? Draft, List<long> Freed)> StandingAsync(Project project, CancellationToken ct)
    {
        Guid? draft = null;
        var freed = new List<long>();
        var runs = await Db.BillingRun.AsNoTracking().Where(r => r.ProjectId == project.Id && r.Status != BillingRunStatus.Discarded).Select(r => new { r.Id, r.DocumentAppId }).ToListAsync(ct);
        foreach (var run in runs)
        {
            switch ((await _scope.Documents.GetAsync(run.DocumentAppId, ct))?.Phase)
            {
                case DocumentPhase.Draft:
                    draft = run.DocumentAppId;
                    break;
                case DocumentPhase.Issued:
                    break;
                default:
                    freed.Add(run.Id);
                    break;
            }
        }

        return (draft, freed);
    }

    /// <summary>The runs of a project, the newest first; numbers and amounts of the invoices only for who may read them.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<BillingRunDto>> RunsAsync(Guid projectId, CancellationToken ct = default)
    {
        _scope.Demand(ProjectsModule.Read);
        if (!_scope.SeesMoney)
        {
            _scope.Actor.Demand(ProjectsModule.Bill);
        }

        var project = await Db.Project.AsNoTracking().FirstOrDefaultAsync(p => p.AppId == projectId, ct) ?? throw ProjectScope.NotFound();
        return await ToDtosAsync(await Db.BillingRun.AsNoTracking().Where(r => r.ProjectId == project.Id).OrderByDescending(r => r.Id).ToListAsync(ct), project.AppId, ct);
    }

    private async Task<List<BillingRunDto>> ToDtosAsync(List<BillingRun> runs, Guid project, CancellationToken ct)
    {
        var sees = _scope.Actor.Has(ProjectScope.ReadInvoices);
        var issued = sees && runs.Count > 0
            ? (await _scope.Invoices.FindAsync([.. runs.Select(r => r.DocumentAppId)], ct)).ToDictionary(i => i.Invoice.AppId)
            : [];
        return
        [
            .. runs.Select(r => new BillingRunDto
            {
                Id = r.AppId,
                ProjectId = project,
                Status = r.Status,
                FromDate = r.FromDate,
                ToDate = r.ToDate,
                Grouping = r.Grouping,
                Hours = r.Hours,
                Amount = r.Amount,
                Currency = r.Currency,
                DocumentId = r.DocumentAppId,
                DocumentNumber = sees ? issued.GetValueOrDefault(r.DocumentAppId)?.Invoice.Number ?? r.DocumentNumber : null,
                InvoicedAmount = issued.GetValueOrDefault(r.DocumentAppId)?.Invoice.Net,
                Created = r.CreateDate,
            }),
        ];
    }

    // ------------------------------------------------------------------------------------------------------------- billing

    /// <summary>Makes the draft of an invoice with the open billable hours. While a draft of the project is there, that one is the answer.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>module_off</c>, <c>not_found</c>, <c>end_before_start</c>, <c>no_customer</c>, <c>contact_locked</c>, <c>no_rate</c>, <c>nothing_to_bill</c>, <c>invoice_exists</c>
    /// (another invoice may have these hours already; <see cref="BillingInput.Again"/> bills them all the same), and what the document core refuses.
    /// </exception>
    public async Task<BillingResultDto> BillAsync(Guid projectId, BillingInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        DemandBilling();
        Check(input);
        Db.ChangeTracker.Clear();
        var (id, existing) = await _scope.Documents.TogetherAsync((work, token) => MakeAsync(projectId, input, work, token), ct);
        var run = await Db.BillingRun.AsNoTracking().FirstAsync(r => r.AppId == id, ct);
        return new BillingResultDto((await ToDtosAsync([run], projectId, ct))[0], existing);
    }

    /// <summary>The draft with everything that belongs to it, in the transaction of the document core. A refusal leaves nothing.</summary>
    private async Task<(Guid Run, bool Existing)> MakeAsync(Guid projectId, BillingInput input, DocumentWorkContext work, CancellationToken ct)
    {
        await using var db = await _scope.Services.JoinAsync<ProjectsDbContext>(work.Connection, work.Transaction, ct);

        // whoever comes second waits here, and then sees what the first one did
        var project = await ProjectScope.HoldAsync(db, projectId, ct);
        foreach (var known in await db.BillingRun.Where(r => r.ProjectId == project.Id && r.Status != BillingRunStatus.Discarded).ToListAsync(ct))
        {
            // the news of an invoice may still be on its way
            await SettleAsync(db, known, ct);
            if (known.Status == BillingRunStatus.Drafted)
            {
                await db.SaveChangesAsync(ct);
                return (known.AppId, true);
            }
        }

        // saved first: the database takes a second draft only when the one before is settled
        await db.SaveChangesAsync(ct);

        var entries = await OpenAsync(db.TimeEntry, project, input, [], ct);
        if (entries.Count == 0)
        {
            throw new BizException("nothing_to_bill", "projects.Error.NothingToBill");
        }

        var customer = project.ContactAppId ?? throw new BizException("no_customer", "projects.Error.NoCustomer");
        if ((await _scope.Contacts.FindAsync(customer, ct))?.Status == ContactStatus.Locked)
        {
            throw new BizException("contact_locked", "projects.Error.ContactLocked");
        }

        var rate = _scope.RateOf(project) ?? throw new BizException("no_rate", "projects.Error.NoRate");
        var grouping = input.Grouping ?? _scope.Grouping;
        var times = await BillableAsync(entries, ct);
        if (!input.Again && await OtherInvoiceAsync(db.BillingRun.AsNoTracking(), project, times, [], ct) is { } other)
        {
            throw other.Number is { } number
                ? new BizException("invoice_exists", "projects.Error.InvoiceExists", number)
                : new BizException("invoice_exists", "projects.Error.InvoiceExists.Draft");
        }

        var invoice = await _scope.Documents.CreateAsync(InvoicingDocuments.Invoice, await InvoiceAsync(project, customer, times, grouping, rate, ct), ct);
        var (from, to) = TimeBilling.Period(times)!.Value;
        var run = new BillingRun
        {
            AppId = Guid.CreateVersion7(),
            Project = project,
            Status = BillingRunStatus.Drafted,
            FromDate = from,
            ToDate = to,
            Grouping = grouping,
            Hours = times.Sum(t => t.Hours),
            Amount = invoice.Totals.Net,
            Currency = invoice.Currency,
            DocumentAppId = invoice.Id,
        };
        db.Add(run);
        foreach (var entry in entries)
        {
            entry.BillingRun = run;
        }

        db.Publish(ProjectsEvents.Billed, 1, new ProjectBilledEvent
        {
            Id = project.AppId,
            Number = project.Number,
            Name = project.Name,
            RunId = run.AppId,
            DocumentId = invoice.Id,
            FromDate = from,
            ToDate = to,
            Hours = run.Hours,
            Amount = run.Amount,
            Currency = run.Currency,
        });
        await db.SaveChangesAsync(ct);
        return (run.AppId, false);
    }

    /// <summary>
    /// The invoice: the customer as it is now, net prices, the days of the hours as its supply, the project as its reference. Its tax case is the one the customer has; without
    /// one it is proposed for a service.
    /// </summary>
    private async Task<DocumentInput> InvoiceAsync(Project project, Guid customer, List<BillableTime> times, TimeGrouping grouping, decimal rate, CancellationToken ct)
    {
        const string type = InvoicingDocuments.Invoice;
        var input = await _scope.Editor.ApplyContactAsync(type, await _scope.Editor.NewAsync(type, _scope.Services.GetRequiredService<IInvoiceDefaults>().Invoice, ct), customer, ct: ct);
        if ((await _scope.Contacts.SnapshotAsync(customer, ct: ct))?.TaxCase is not { Length: > 0 } own || own != input.TaxCase)
        {
            var taxes = _scope.Services.GetRequiredService<ITaxProfiles>();
            var situation = await taxes.SituationAsync(TaxDirection.Output, input.Contact, SupplyKind.Service, ct);
            input = input with { TaxCase = TaxEngine.Suggest(await taxes.ForCompanyAsync(ct), situation) };
        }

        var (from, to) = TimeBilling.Period(times)!.Value;
        input = input with
        {
            PriceMode = PriceMode.Net,
            SupplyDate = from,
            SupplyDateTo = to == from ? null : to,
            Reference = project.Number,
            Subject = project.Name,
        };
        var item = await ItemAsync(project, ct);
        var language = await LanguageAsync(project, ct);
        var lines = new List<DocumentLineInput>();
        foreach (var line in Lines(times, grouping, rate, item, language))
        {
            var made = item is null
                ? new DocumentLineInput { Quantity = line.Hours, UnitPrice = line.UnitPrice, RateClass = TaxRateClasses.Standard }
                : await _scope.Editor.ResolveLineAsync(type, input, item.AppId, line.Hours, line.UnitPrice, ct);
            lines.Add(made with { Name = line.Name, Description = line.Description, Unit = Text.In(language, UnitKey) });
        }

        return input with { Lines = lines };
    }

    /// <summary>The lines as the invoice has them: the service of the project or "Arbeitszeit", below it the person or the day and what was done.</summary>
    private static List<BillingLineDto> Lines(List<BillableTime> times, TimeGrouping grouping, decimal rate, ItemRef? item, string language) =>
    [
        .. TimeBilling.Lines(times, grouping, rate).Select(l => new BillingLineDto(
            item?.Name ?? Text.In(language, "projects.Invoice.Work"),
            l.PersonName ?? (l.Day is { } day ? string.Join(": ", new[] { ProjectScope.Day(day, language), l.Description }.Where(t => !string.IsNullOrEmpty(t))) : null),
            l.Hours,
            l.UnitPrice,
            l.Amount)),
    ];

    /// <summary>The service of the project; null when it has none, or the module items is off or does not know it any more.</summary>
    private async Task<ItemRef?> ItemAsync(Project project, CancellationToken ct) => project.ItemAppId is { } id ? await _scope.Items.FindAsync(id, ct) : null;

    /// <summary>The language of the invoice: the customer's, else the company's.</summary>
    private async Task<string> LanguageAsync(Project project, CancellationToken ct) => BizLanguages.Normalize(
        (project.ContactAppId is { } customer ? (await _scope.Contacts.SnapshotAsync(customer, ct: ct))?.Language : null) ?? (await _scope.CompanyAsync(ct)).Language);

    /// <summary>The billable hours on no invoice, or in one of the runs <paramref name="freed"/>, from the days of <paramref name="input"/>; without an end until today, what is booked ahead waits.</summary>
    private async Task<List<TimeEntry>> OpenAsync(IQueryable<TimeEntry> entries, Project project, BillingInput input, List<long> freed, CancellationToken ct)
    {
        var (from, to) = (input.From ?? DateOnly.MinValue, input.To ?? await _scope.TodayAsync(ct));
        return await entries.Where(t => t.ProjectId == project.Id && t.Billable && (t.BillingRunId == null || freed.Contains(t.BillingRunId.Value)) && t.WorkDate >= from && t.WorkDate <= to)
            .OrderBy(t => t.WorkDate).ThenBy(t => t.Id).ToListAsync(ct);
    }

    private async Task<List<BillableTime>> BillableAsync(List<TimeEntry> entries, CancellationToken ct)
    {
        var names = await _scope.NamesAsync(entries.Select(e => e.PersonId), ct);
        return [.. entries.Select(e => new BillableTime(e.PersonId, names.GetValueOrDefault(e.PersonId) ?? e.PersonName, e.WorkDate, e.Hours, e.Description))];
    }

    private void DemandBilling()
    {
        _scope.Demand(ProjectsModule.Read);
        if (!_scope.Invoices.Available)
        {
            throw new BizException("module_off", "projects.Error.InvoicingOff");
        }

        _scope.Demand(ProjectsModule.Bill, ProjectScope.WriteInvoices, ProjectScope.ReadInvoices);
    }

    private static void Check(BillingInput input)
    {
        if (input is { From: { } from, To: { } to } && to < from)
        {
            throw ProjectScope.At(nameof(input.To), "end_before_start", "projects.Error.EndBeforeStart");
        }

        if (input.Grouping is { } grouping && !Enum.IsDefined(grouping))
        {
            throw ProjectScope.At(nameof(input.Grouping), "invalid", "projects.Error.Grouping");
        }
    }

    // ------------------------------------------------------------------------------------------------------------- what became of the invoice

    /// <summary>Looks at an invoice something happened to: issued, its hours are billed; deleted or cancelled, they are free again. As the system of the company.</summary>
    internal async Task FollowAsync(Guid document, CancellationToken ct)
    {
        if (!_scope.Invoices.Available)
        {
            return;
        }

        Db.ChangeTracker.Clear();
        var project = await Db.BillingRun.AsNoTracking().Where(r => r.DocumentAppId == document && r.Status != BillingRunStatus.Discarded).Select(r => (Guid?)r.Project!.AppId).FirstOrDefaultAsync(ct);
        if (project is not { } id)
        {
            return;
        }

        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await ProjectScope.HoldAsync(Db, id, ct);
        if (await Db.BillingRun.FirstOrDefaultAsync(r => r.DocumentAppId == document && r.Status != BillingRunStatus.Discarded, ct) is { } run)
        {
            await SettleAsync(Db, run, ct);
            await Db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Makes up for what nobody told: the module, or the one of the invoices, was off. While the module invoicing is off nothing is known about the invoices, and their hours
    /// stay where they are.
    /// </summary>
    public async Task CatchUpAsync(CancellationToken ct = default)
    {
        if (_scope.Actor.CompanyId is not { } company || !_scope.Invoices.Available)
        {
            return;
        }

        // whoever switched the module on need not be allowed to read invoices
        using (_scope.Host.RunAs(BizActor.System(company)))
        {
            var runs = await Db.BillingRun.AsNoTracking().Where(r => r.Status != BillingRunStatus.Discarded).Select(r => new { r.DocumentAppId, r.Status }).ToListAsync(ct);
            foreach (var part in runs.Chunk(200))
            {
                var issued = (await _scope.Invoices.FindAsync([.. part.Select(r => r.DocumentAppId)], ct)).ToDictionary(i => i.Invoice.AppId, i => i.Phase);
                foreach (var run in part.Where(r => r.Status != BillingRunStatus.Issued || issued.GetValueOrDefault(r.DocumentAppId) != DocumentPhase.Issued))
                {
                    await FollowAsync(run.DocumentAppId, ct);
                }
            }
        }
    }

    /// <summary>Brings <paramref name="run"/> of a held project to where its invoice stands now.</summary>
    private async Task SettleAsync(ProjectsDbContext db, BillingRun run, CancellationToken ct)
    {
        var invoice = await _scope.Documents.GetAsync(run.DocumentAppId, ct);
        switch (invoice?.Phase)
        {
            case DocumentPhase.Draft:
                return;
            case DocumentPhase.Issued:
                (run.Status, run.DocumentNumber) = (BillingRunStatus.Issued, invoice.Number);
                return;
            default:
                // deleted as a draft, or taken back completely
                (run.Status, run.DocumentNumber) = (BillingRunStatus.Discarded, invoice?.Number ?? run.DocumentNumber);
                foreach (var entry in await db.TimeEntry.Where(t => t.BillingRunId == run.Id).ToListAsync(ct))
                {
                    entry.BillingRunId = null;
                }

                return;
        }
    }
}

/// <summary>What the module invoicing and the document core tell: every news only says which invoice to look at, so twice, late and in any order come to the same.</summary>
internal sealed class BillingHandler(ProjectBillingService billing) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope.Type switch
        {
            ModuleEvents.Enabled => billing.CatchUpAsync(ct),
            DocumentEvents.Deleted => envelope.DataAs<DocumentDeletedEvent>() is { TypeId: InvoicingDocuments.Invoice } deleted ? billing.FollowAsync(deleted.AppId, ct) : Task.CompletedTask,
            _ => billing.FollowAsync(envelope.DataAs<InvoiceEvent>().AppId, ct),
        };
    }
}

/// <summary>The feature of billing: there while the module invoicing is on.</summary>
internal sealed class BillingCondition(IModules modules) : IFeatureCondition
{
    public Task<bool> IsAvailableAsync(long companyId, CancellationToken ct) => Task.FromResult(modules.IsOn(ModuleIds.Invoicing, companyId));
}
