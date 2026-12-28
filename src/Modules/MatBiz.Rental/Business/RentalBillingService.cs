using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rental;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Rental;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Rental.Data;
using MatBiz.Rental.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Rental.Business;

/// <summary>
/// Makes invoice drafts of the rent (E-12), section by section. The draft and the days it bills are one transaction on the held row of the contract, so a day is on one invoice at most,
/// whoever clicks how often: when nothing new is due, the draft that is there is the answer. When a draft is deleted or its invoice cancelled, its days can be billed again; what counts is
/// always how the document stands, never the order the news of it comes in. A copy of an invoice has no days of its own: it neither bills nor frees any.
/// </summary>
public sealed class RentalBillingService
{
    private readonly RentalScope _scope;
    private readonly RentalContractService _contracts;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal RentalBillingService(RentalScope scope, RentalContractService contracts)
    {
        _scope = scope;
        _contracts = contracts;
    }

    private RentalDbContext Db => _scope.Db;

    /// <summary>Whether the one who acts may bill rent: with the right for it, and with invoices to read and write.</summary>
    public bool MayBill => _scope.Actor.Has(RentalModule.Bill) && _scope.Actor.Has(RentalModule.ReadInvoices) && _scope.Actor.Has(RentalModule.WriteInvoices);

    private void Demand() => _scope.Demand(RentalModule.Read, RentalModule.Bill, RentalModule.ReadInvoices, RentalModule.WriteInvoices);

    // ------------------------------------------------------------------------------------------------------------- what would be billed

    /// <summary>The contracts with rent that is over on <paramref name="until"/> (null for today, and for everything once all is back) and on no invoice.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<RentalDueDto>> DueAsync(DateOnly? until = null, CancellationToken ct = default)
    {
        Demand();
        var due = new List<RentalDueDto>();
        foreach (var id in await Db.RentalContract.AsNoTracking().Where(c => c.Status == RentalStatus.Out || c.Status == RentalStatus.Returned).OrderBy(c => c.Number).Select(c => c.AppId).ToListAsync(ct))
        {
            if (await PreviewAsync(id, until, ct) is { } one && (one.Amount > 0m || one.Retained > 0m))
            {
                due.Add(one);
            }
        }

        return due;
    }

    /// <summary>What a contract would bill now; it changes nothing. A draft or invoice that is gone while the news of it is on its way counts as gone.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<RentalDueDto> PreviewAsync(Guid contractId, DateOnly? until = null, CancellationToken ct = default)
    {
        Demand();
        var contract = await Db.RentalContract.AsNoTracking().FirstOrDefaultAsync(c => c.AppId == contractId, ct) ?? throw RentalScope.NotFound();
        var lines = await Db.RentalLine.AsNoTracking().Include(l => l.Unit).Where(l => l.ContractId == contract.Id).OrderBy(l => l.Id).ToListAsync(ct);
        var billed = await Db.RentalBilling.AsNoTracking().Where(b => b.ContractId == contract.Id).ToListAsync(ct);
        var kept = await Db.RentalDeposit.AsNoTracking().Where(d => d.ContractId == contract.Id && d.InvoiceTaxCase != null).ToListAsync(ct);
        var gone = new HashSet<Guid>();
        foreach (var invoice in billed.Select(b => b.InvoiceId).Concat(kept.Select(k => k.InvoiceId).OfType<Guid>()).Distinct())
        {
            if ((await _scope.Documents.GetAsync(invoice, ct))?.Phase is not (DocumentPhase.Draft or DocumentPhase.Issued))
            {
                gone.Add(invoice);
            }
        }

        var day = until ?? RentalScope.DueUntil(contract, await _scope.TodayAsync(ct));
        var open = RentalRules.IsBillable(contract.Status) ? Open(contract, lines, [.. billed.Where(b => !gone.Contains(b.InvoiceId))], day) : [];
        var (now, later) = await SplitAsync(contract, open, ct);
        return new RentalDueDto
        {
            ContractId = contract.AppId,
            Number = contract.Number,
            ContactName = contract.ContactName,
            Until = day,
            Amount = now.Sum(o => o.Amount),
            Retained = GoesAlong(later) ? kept.Where(k => k.InvoiceId is not { } on || gone.Contains(on)).Sum(k => k.Amount) : 0m,
            Following = later.Sum(o => o.Amount),
            Currency = (await _scope.CompanyAsync(ct)).Currency,
            Sections = [.. now.Select(o => new RentalSectionDto(o.Line.AppId, o.Line.Unit!.Name, o.Line.Quantity, o.Section.Period.From, o.Section.Period.To, o.Amount))],
        };
    }

    /// <summary>The sections of what was handed out that are over on <paramref name="until"/> and on no invoice.</summary>
    private static List<OpenSection> Open(RentalContract contract, IEnumerable<RentalLine> lines, IReadOnlyCollection<RentalBilling> billed, DateOnly until) =>
        [.. lines.Where(l => l.HandedOutOn is not null).SelectMany(l => RentalScope.Open(l, contract.BillingCycle, billed, until).Select(s => new OpenSection(l, s)))];

    /// <summary>
    /// What of <paramref name="open"/> goes on one invoice, and what has to wait for the next one. An invoice has one day of supply, and with it one tax rate; every section is a supply of its
    /// own with the rate of its last day. So the oldest sections go together as long as their rate is the same. Days that cost nothing go along with the ones that do, and never make
    /// an invoice alone. Page and draft ask here, so both say the same sum.
    /// </summary>
    private async Task<(List<OpenSection> Now, List<OpenSection> Later)> SplitAsync(RentalContract contract, List<OpenSection> open, CancellationToken ct)
    {
        var days = open.Select(o => o.Section.Period.To).Distinct().Order().ToList();
        if (days.Count < 2 || open.Where(o => o.Amount > 0m).Min(o => (DateOnly?)o.Section.Period.To) is not { } first)
        {
            return (open, []);
        }

        var profile = await _scope.Services.GetRequiredService<ITaxProfiles>().ForCompanyAsync(ct);
        if (!profile.Rates.Any(r => r.RateClass == TaxRateClasses.Standard && r.ValidFrom > days[0] && r.ValidFrom <= days[^1]))
        {
            // the usual case: nothing changes between the first and the last day, whatever the tax case is
            return (open, []);
        }

        // a customer that is gone gets no invoice; what would be due is said with the rates at home
        var head = await _scope.Contacts.FindAsync(contract.ContactId, ct) is null or { Status: ContactStatus.Locked } ? null : (await HeadAsync(contract, profile, ct)).Input;
        var percent = PercentOn(first);
        if (days.Where(d => d > first && PercentOn(d) != percent).Select(d => (DateOnly?)d).FirstOrDefault() is not { } next)
        {
            return (open, []);
        }

        var later = open.Where(o => o.Section.Period.To >= next).ToList();
        return ([.. open.Except(later)], later);

        decimal? PercentOn(DateOnly day) => head is null
            ? profile.Rate(TaxRateClasses.Standard, day)?.Percent
            : TaxEngine.Decide(profile, head.TaxCase, TaxRateClasses.Standard, day, head.Contact?.Country).Value?.Percent;
    }

    /// <summary>Whether what is kept of the deposit goes along: on the last invoice, when some follow.</summary>
    private static bool GoesAlong(IEnumerable<OpenSection> later) => later.All(o => o.Amount == 0m);

    /// <summary>
    /// The invoice (or draft) that names a contract as its reference although nothing of the contract stands on it: a copy of one that was cancelled, for instance. Null for none, and for
    /// who may not bill.
    /// </summary>
    public async Task<RentalInvoiceRef?> OtherInvoiceAsync(RentalContractDto contract, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return MayBill && RentalRules.IsBillable(contract.Status)
            ? await OtherInvoiceAsync(contract.Number, [.. contract.Billings.Select(b => b.InvoiceId), .. contract.Deposits.Select(d => d.InvoiceId).OfType<Guid>()], ct)
            : null;
    }

    private async Task<RentalInvoiceRef?> OtherInvoiceAsync(string number, IReadOnlyCollection<Guid> own, CancellationToken ct)
    {
        foreach (var phase in new[] { DocumentPhase.Issued, DocumentPhase.Draft })
        {
            for (var page = 1; ; page++)
            {
                var found = await _scope.Documents.ListAsync(new DocumentQuery(InvoicingDocuments.Invoice, Phase: phase, Page: new PageQuery(page, 100)) { Reference = number }, ct);
                if (found.Items.FirstOrDefault(i => !own.Contains(i.Id)) is { } other)
                {
                    return new RentalInvoiceRef(other.Id, other.Number);
                }

                if (found.Items.Count < found.PageSize)
                {
                    break;
                }
            }
        }

        return null;
    }

    // ------------------------------------------------------------------------------------------------------------- billing

    /// <summary>
    /// Makes the draft of an invoice with every section that is over on <paramref name="until"/> and on no invoice, and with what was kept of the deposit when somebody chose that. When
    /// nothing is due and a draft of the contract is there, that one is the answer. When the tax rate changes between the sections, those with the next one wait for the next call.
    /// </summary>
    /// <param name="contractId">The contract.</param>
    /// <param name="until">The last day a section may end on; null for today, and for everything once all is back.</param>
    /// <param name="revision">The revision the caller saw; null does not check.</param>
    /// <param name="again">Bills although another invoice names the contract already (<see cref="OtherInvoiceAsync(RentalContractDto, CancellationToken)"/>).</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>not_billable</c>, <c>nothing_to_bill</c>, <c>contact_locked</c>, <c>invoice_exists</c>, <c>tax_case</c>,
    /// <c>no_rate</c>, and what the document core refuses.
    /// </exception>
    public async Task<RentalBillResultDto> BillAsync(Guid contractId, DateOnly? until = null, long? revision = null, bool again = false, CancellationToken ct = default)
    {
        Demand();
        Db.ChangeTracker.Clear();
        var (invoice, existing) = await _scope.Documents.TogetherAsync((work, token) => MakeAsync(contractId, until, revision, again, work, token), ct);
        return new RentalBillResultDto(await _contracts.FindAsync(contractId, ct) ?? throw RentalScope.NotFound(), invoice, existing);
    }

    /// <summary>The draft with the days it bills, in the transaction of the document core. A refusal leaves nothing.</summary>
    private async Task<(Guid Invoice, bool Existing)> MakeAsync(Guid contractId, DateOnly? until, long? revision, bool again, DocumentWorkContext work, CancellationToken ct)
    {
        await using var db = await _scope.Services.JoinAsync<RentalDbContext>(work.Connection, work.Transaction, ct);

        // whoever comes second waits here, and then sees what the first one did
        var contract = await RentalScope.HoldAsync(db, contractId, ct);
        var seen = contract.Revision;

        // the news of an invoice may still be on its way; saved first: the days that are free again can be billed only then
        var draft = await SettleAsync(db, contract, ct);

        var lines = await RentalScope.LinesAsync(db, contract, ct);
        var billed = await db.RentalBilling.Where(b => b.ContractId == contract.Id).ToListAsync(ct);
        var kept = await db.RentalDeposit.Where(d => d.ContractId == contract.Id && d.InvoiceTaxCase != null).OrderBy(d => d.Id).ToListAsync(ct);
        kept.ForEach(k => k.Contract = contract);
        var goesAlong = kept.Where(k => k.InvoiceId is null).ToList();
        var open = RentalRules.IsBillable(contract.Status) ? Open(contract, lines, billed, until ?? RentalScope.DueUntil(contract, await _scope.TodayAsync(ct))) : [];
        if (goesAlong.Count == 0 && open.Sum(o => o.Amount) == 0m)
        {
            // days that cost nothing wait for the ones that do
            return draft is { } known ? (known, true)
                : throw (RentalRules.IsBillable(contract.Status) ? new BizException("nothing_to_bill", "rental.Error.NothingToBill") : new BizException("not_billable", "rental.Error.NotBillable"));
        }

        if (revision is { } asked && asked != seen)
        {
            throw new BizConflictException(seen);
        }

        if (await _scope.Contacts.FindAsync(contract.ContactId, ct) is null or { Status: ContactStatus.Locked })
        {
            throw RentalScope.At(nameof(contract.ContactId), "contact_locked", "rental.Error.ContactLocked");
        }

        if (!again && await OtherInvoiceAsync(contract.Number, [.. billed.Select(b => b.InvoiceId), .. kept.Select(k => k.InvoiceId).OfType<Guid>()], ct) is { } other)
        {
            throw other.Number is { } number
                ? new BizException("invoice_exists", "rental.Error.InvoiceExists", number)
                : new BizException("invoice_exists", "rental.Error.InvoiceExists.Draft");
        }

        (open, var later) = await SplitAsync(contract, open, ct);
        if (!GoesAlong(later))
        {
            goesAlong.Clear();
        }

        // every line has an id we know: whoever takes one out of the draft is told on the contract
        var rows = open.Select(o => new RentalBilling
        {
            AppId = Guid.CreateVersion7(), Contract = contract, Line = o.Line, FromDate = o.Section.Period.From, ToDate = o.Section.Period.To, Amount = o.Amount, InvoiceLineId = Guid.CreateVersion7(),
        }).ToList();
        goesAlong.ForEach(k => k.InvoiceLineId = Guid.CreateVersion7());
        var invoice = await _scope.Documents.CreateAsync(InvoicingDocuments.Invoice, await InvoiceAsync(contract, open, [.. rows.Select(r => r.InvoiceLineId)], goesAlong, ct), ct);
        rows.ForEach(r => r.InvoiceId = invoice.Id);
        db.AddRange(rows);
        goesAlong.ForEach(k => k.InvoiceId = invoice.Id);
        db.Publish(RentalEvents.Billed, 1, new RentalBilledEvent
        {
            Id = contract.AppId,
            Number = contract.Number,
            ContactId = contract.ContactId,
            InvoiceId = invoice.Id,
            FromDate = open.Min(o => (DateOnly?)o.Section.Period.From),
            ToDate = open.Max(o => (DateOnly?)o.Section.Period.To),
            Amount = open.Sum(o => o.Amount),
            Currency = invoice.Currency,
        });
        await _scope.SaveAsync(db, contract, ct);
        return (invoice.Id, false);
    }

    /// <summary>
    /// The customer as it is now, and the tax case of its invoice: the one the customer has; without one it is proposed for a service.
    /// </summary>
    private async Task<(DocumentInput Input, string? Language)> HeadAsync(RentalContract contract, TaxProfile profile, CancellationToken ct)
    {
        const string type = InvoicingDocuments.Invoice;
        var taxes = _scope.Services.GetRequiredService<ITaxProfiles>();
        var input = await _scope.Editor.ApplyContactAsync(type, await _scope.Editor.NewAsync(type, _scope.Services.GetRequiredService<IInvoiceDefaults>().Invoice, ct), contract.ContactId, ct: ct);
        var snapshot = await _scope.Contacts.SnapshotAsync(contract.ContactId, ct: ct);
        if (snapshot?.TaxCase is not { Length: > 0 } own || own != input.TaxCase)
        {
            input = input with { TaxCase = TaxEngine.Suggest(profile, await taxes.SituationAsync(TaxDirection.Output, input.Contact, SupplyKind.Service, ct)) };
        }

        return (input, snapshot?.Language);
    }

    /// <summary>
    /// The invoice: the customer with its tax case, net prices, the days that are billed as its supply, the contract as its reference, a line for every section with its id of
    /// <paramref name="ids"/>. What is kept of the deposit has the case a person chose.
    /// </summary>
    private async Task<DocumentInput> InvoiceAsync(RentalContract contract, List<OpenSection> open, List<Guid> ids, List<RentalDeposit> kept, CancellationToken ct)
    {
        var taxes = _scope.Services.GetRequiredService<ITaxProfiles>();
        var profile = await taxes.ForCompanyAsync(ct);
        var (input, spoken) = await HeadAsync(contract, profile, ct);
        var language = BizLanguages.Normalize(spoken ?? (await _scope.CompanyAsync(ct)).Language);
        var from = open.Min(o => (DateOnly?)o.Section.Period.From) ?? kept.Min(k => k.Date);
        var to = open.Max(o => (DateOnly?)o.Section.Period.To) ?? kept.Max(k => k.Date);
        input = input with
        {
            PriceMode = PriceMode.Net,
            SupplyDate = from,
            SupplyDateTo = to == from ? null : to,
            Reference = contract.Number,
            Subject = Text.In(language, "rental.Invoice.Subject", contract.Number),
        };

        var lines = new List<DocumentLineInput>();
        foreach (var ((line, section), id) in open.Zip(ids))
        {
            lines.Add(new DocumentLineInput
            {
                Id = id,
                Name = line.Unit!.Name,
                Description = Span(section.Period, language) + (section.Amount == 0m ? "\n" + Text.In(language, "rental.Invoice.Included") : string.Empty),
                Unit = Text.In(language, "rental.Invoice.Unit"),
                Quantity = line.Quantity,
                UnitPrice = section.Amount,
                RateClass = TaxRateClasses.Standard,
            });
        }

        // the money that is kept has its tax inside, as somebody chose it: the invoice comes to exactly that amount
        var day = SupplyDay.Of(input.DocumentDate ?? await _scope.TodayAsync(ct), input.SupplyDate, input.SupplyDateTo);
        var rates = await taxes.PriceRatesAsync(day, ct);
        foreach (var entry in kept)
        {
            var chosen = profile.Offered(TaxDirection.Output).FirstOrDefault(c => c.Key == entry.InvoiceTaxCase) ?? throw new BizException("tax_case", "rental.Error.TaxCase");
            var net = chosen.RateRule switch
            {
                TaxRateRule.None => entry.Amount,

                // the rate of the country the customer lives in, as the document takes it
                TaxRateRule.Destination => TaxEngine.Decide(profile, chosen.Key, TaxRateClasses.Standard, day, input.Contact?.Country).Value is { } there ? TaxMath.NetOfGross(entry.Amount, there.Percent) : null,
                _ => rates.Convert(entry.Amount, PriceMode.Gross, PriceMode.Net, TaxRateClasses.Standard),
            };
            lines.Add(new DocumentLineInput
            {
                Id = entry.InvoiceLineId,
                Name = Text.In(language, "rental.Invoice.Retained"),
                Description = entry.Reason,
                Quantity = 1m,
                UnitPrice = net ?? throw new BizException("no_rate", "rental.Error.NoRate"),
                TaxCase = chosen.Key,
                RateClass = TaxRateClasses.Standard,
            });
        }

        return input with { Lines = lines };
    }

    private static string Span(RentalPeriod period, string language)
    {
        var culture = HomeClock.CultureOf(language);
        return period.Days == 1
            ? Text.In(language, "rental.Invoice.Day", period.From.ToString("d", culture))
            : Text.In(language, "rental.Invoice.Period", period.From.ToString("d", culture), period.To.ToString("d", culture), period.Days.ToString(culture));
    }

    /// <summary>
    /// Opens again what somebody took out of its invoice or draft (<see cref="RentalContractDto.HasMissing"/>), so it can be billed once more. Never by itself: whoever wrote one line instead
    /// of several has billed everything, and only that person knows. Nothing missing changes nothing.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>contract_closed</c>.</exception>
    public async Task<RentalContractDto> ReopenAsync(Guid contractId, long? revision = null, CancellationToken ct = default)
    {
        Demand();
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            var contract = await RentalScope.HoldAsync(Db, contractId, ct);
            var billed = await Db.RentalBilling.Where(b => b.ContractId == contract.Id).ToListAsync(ct);
            var kept = await Db.RentalDeposit.Where(d => d.ContractId == contract.Id && d.InvoiceId != null).ToListAsync(ct);
            kept.ForEach(k => k.Contract = contract);
            var missing = await _scope.MissingAsync(billed, kept, ct);
            if (missing.Count > 0)
            {
                Db.ExpectRevision(contract, revision);
                if (!RentalRules.IsBillable(contract.Status))
                {
                    throw new BizException("contract_closed", "rental.Error.ContractClosed");
                }

                billed.Where(b => missing.Contains(b.InvoiceLineId)).ToList().ForEach(b => b.UpdateState = UpdateState.Deleted);
                kept.Where(k => missing.Contains(k.InvoiceLineId!.Value)).ToList().ForEach(k => (k.InvoiceId, k.InvoiceLineId) = (null, null));
                await _scope.SaveAsync(Db, contract, ct);
            }

            await transaction.CommitAsync(ct);
        }

        return await _contracts.FindAsync(contractId, ct) ?? throw RentalScope.NotFound();
    }

    // ------------------------------------------------------------------------------------------------------------- what became of the invoice

    /// <summary>Looks at an invoice something happened to: issued, its number is kept; deleted as a draft or cancelled, its days can be billed again. As the system of the company.</summary>
    internal async Task FollowAsync(Guid document, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        var id = await Db.RentalBilling.AsNoTracking().Where(b => b.InvoiceId == document).Select(b => (Guid?)b.Contract!.AppId).FirstOrDefaultAsync(ct)
            ?? await Db.RentalDeposit.AsNoTracking().Where(d => d.InvoiceId == document).Select(d => (Guid?)d.Contract!.AppId).FirstOrDefaultAsync(ct);
        if (id is not { } contract)
        {
            return;
        }

        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await SettleAsync(Db, await RentalScope.HoldAsync(Db, contract, ct), ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Makes up for what nobody told while the module was off. As the system of the company.</summary>
    internal async Task CatchUpAsync(CancellationToken ct)
    {
        var invoices = await Db.RentalBilling.AsNoTracking().Select(b => b.InvoiceId).Union(Db.RentalDeposit.AsNoTracking().Where(d => d.InvoiceId != null).Select(d => d.InvoiceId!.Value)).ToListAsync(ct);
        foreach (var invoice in invoices)
        {
            await FollowAsync(invoice, ct);
        }
    }

    /// <summary>
    /// Brings what a held contract billed to where its invoices stand now, and saves it. A closed contract whose rent is on no invoice any more is not closed any more.
    /// </summary>
    /// <returns>The newest draft that is still there; null for none.</returns>
    private async Task<Guid?> SettleAsync(RentalDbContext db, RentalContract contract, CancellationToken ct)
    {
        var billings = await db.RentalBilling.Where(b => b.ContractId == contract.Id).OrderBy(b => b.Id).ToListAsync(ct);
        var kept = await db.RentalDeposit.Where(d => d.ContractId == contract.Id && d.InvoiceId != null).OrderBy(d => d.Id).ToListAsync(ct);
        kept.ForEach(k => k.Contract = contract);
        Guid? draft = null;
        var freed = false;
        foreach (var id in billings.Select(b => b.InvoiceId).Concat(kept.Select(k => k.InvoiceId!.Value)).Distinct().ToList())
        {
            var (rows, entries) = (billings.Where(b => b.InvoiceId == id).ToList(), kept.Where(k => k.InvoiceId == id).ToList());
            var invoice = await _scope.Documents.GetAsync(id, ct);
            switch (invoice?.Phase)
            {
                case DocumentPhase.Draft:
                    draft = id;
                    break;
                case DocumentPhase.Issued:
                    rows.ForEach(r => r.InvoiceNumber = invoice.Number);
                    break;
                default:
                    // deleted as a draft, or taken back completely
                    rows.ForEach(r => r.UpdateState = UpdateState.Deleted);
                    entries.ForEach(e => (e.InvoiceId, e.InvoiceLineId) = (null, null));
                    freed = true;
                    contract.Status = contract.Status == RentalStatus.Closed ? RentalStatus.Returned : contract.Status;
                    break;
            }
        }

        if (freed)
        {
            await _scope.SaveAsync(db, contract, ct);
        }
        else if (db.ChangeTracker.HasChanges())
        {
            // the number of an invoice that was issued: no page decides by it
            db.ShowAnew(contract);
            await db.SaveChangesAsync(ct);
        }

        return draft;
    }

    /// <summary>Days of a line that can be billed.</summary>
    private readonly record struct OpenSection(RentalLine Line, RentalSection Section)
    {
        public decimal Amount => Line.Quantity * Section.Amount;
    }
}

/// <summary>An invoice that names a contract (<see cref="RentalBillingService.OtherInvoiceAsync(RentalContractDto, CancellationToken)"/>).</summary>
/// <param name="Id">The invoice or its draft.</param>
/// <param name="Number">Its number; null for a draft.</param>
public sealed record RentalInvoiceRef(Guid Id, string? Number);

/// <summary>What the module invoicing and the document core tell: every news only says which invoice to look at, so twice, late and in any order come to the same.</summary>
internal sealed class RentalBillingHandler(RentalBillingService billing) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope.Type == DocumentEvents.Deleted
            ? envelope.DataAs<DocumentDeletedEvent>() is { TypeId: InvoicingDocuments.Invoice } deleted ? billing.FollowAsync(deleted.AppId, ct) : Task.CompletedTask
            : billing.FollowAsync(envelope.DataAs<InvoiceEvent>().AppId, ct);
    }
}
