using MatBiz.Contacts.Business;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Projects;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain.Companies;
using MatBiz.Domain.Tax;
using MatBiz.Invoicing.Business;
using MatBiz.Items.Business;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Payments.Business;
using MatBiz.Projects.Business;
using MatBiz.Sales.Business;
using MatBiz.Subscriptions.Business;

namespace MatBiz.Web.Demo;

/// <summary>
/// The sample company of the industry "Dienstleistung" (B-02): „Nordkurs Beratung GmbH" in Hamburg, made with the industry like any new company and filled
/// through the public services of the modules: four customers, four services, two projects with the hours of two persons, a subscription, an open quote and
/// invoices. It lies here because only this layer knows every module.
/// </summary>
/// <remarks>
/// It runs after every seeder of Klangwerk, works in a scope of its own (contracts of other modules are chosen for the company when they are made) and leaves
/// <see cref="DemoContext.CompanyId"/> and the ids of Klangwerk alone. Its two persons are members of this company only; the test account finds it as an
/// administrator. Only what is missing is made: each kind of record is written when the company has none of it.
/// </remarks>
public sealed class DienstleistungDemo(CompanyService companies, CompanyCreationService creation, IServiceScopeFactory scopes) : IDemoData
{
    /// <summary>The industry.</summary>
    public const string Edition = "dienstleistung";

    /// <summary>The key the company is remembered under.</summary>
    public const string CompanyKey = "company.nordkurs";

    /// <summary>The name of the company.</summary>
    public const string CompanyName = "Nordkurs Beratung GmbH";

    /// <summary>The customer with a framework contract; the project that is under way is for it.</summary>
    public const string Hotel = "Hotel Hafenblick KG";

    /// <summary>The customer with the subscription and the project that is over its budget.</summary>
    public const string Studio = "Studio Nordlicht";

    /// <summary>The customer whose invoice is overdue.</summary>
    public const string Practice = "Praxis Dr. Albers";

    /// <summary>The customer in Austria.</summary>
    public const string Abroad = "Donaublick Hotelbetriebs GmbH";

    private const string Consulting = "Beratung";
    private const string Workshop = "Workshop";
    private const string Care = "Betreuung";
    private const string Travel = "Reisekosten";

    public int Order => 950;

    public string Key => "editions.dienstleistung";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var company = await CompanyAsync(context, ct);
        await using var scope = scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(company)))
        {
            await new Seeding(scope.ServiceProvider, context.Today, ct).RunAsync();
        }
    }

    private async Task<long> CompanyAsync(DemoContext context, CancellationToken ct)
    {
        var slug = Slug.From(CompanyName);
        var found = (await companies.ListAsync(new CompanyQuery(Search: slug), ct)).Items.FirstOrDefault(c => c.Slug == slug);
        var appId = found?.Id ?? (await creation.CreateAsync(
            new CompanyInput
            {
                Name = CompanyName,
                Slug = slug,
                Street = "Gro\u00dfe Elbstra\u00dfe 146",
                PostalCode = "22767",
                City = "Hamburg",
                Country = "DE",
                Email = "kontakt@nordkurs.example",
                Website = "https://nordkurs.example",
                Phone = "+49 40 5550 177",
                Manager = "Gesch\u00e4ftsf\u00fchrerin: Mara Lindqvist",
                TaxNumber = "27/123/45678",
                VatId = "DE305511829",
                Register = "Amtsgericht Hamburg, HRB 162907",
                Language = "de",
                TimeZone = "Europe/Berlin",
            },
            Edition,
            ct)).CompanyId;
        var id = await companies.IdOfAsync(appId, ct) ?? throw new InvalidOperationException("The sample company is gone.");
        context.Remember(CompanyKey, id);
        context.Remember(CompanyKey, appId);
        return id;
    }

    /// <summary>What is done inside the company, with the services of a scope that acts in it.</summary>
    private sealed class Seeding(IServiceProvider services, DateOnly today, CancellationToken ct)
    {
        private readonly IDocuments _documents = services.GetRequiredService<IDocuments>();
        private readonly IDocumentEditor _editor = services.GetRequiredService<IDocumentEditor>();
        private readonly ProjectService _projects = services.GetRequiredService<ProjectService>();

        public async Task RunAsync()
        {
            await BankAccountAsync();
            var (mara, jonas) = (await PersonAsync("Mara Lindqvist", RoleRules.Manager), await PersonAsync("Jonas Petersen", RoleRules.Staff));
            var customers = await CustomersAsync();
            var items = await ItemsAsync();

            // the invoices in the order of their dates, as their numbers count
            var writes = (await _documents.SummaryAsync(new DocumentQuery(InvoicingDocuments.Invoice), ct)).Count == 0;
            if (writes)
            {
                await IssueAsync(await InvoiceAsync(customers[Practice], today.AddDays(-40), "Workshop Praxisabl\u00e4ufe", [(items[Workshop], 1m), (items[Travel], 24m)]));
            }

            var subscription = await SubscriptionAsync(customers[Studio], items[Care]);
            if (writes)
            {
                await IssueAsync(await InvoiceAsync(customers[Abroad], today.AddDays(-9), "Workshop Betriebskonzept", [(items[Workshop], 2m), (items[Travel], 930m)]));
            }

            await ProjectsAsync(customers, items[Consulting], mara, jonas);
            if (subscription is { NextRunDate: { } next } && next <= today)
            {
                var run = await services.GetRequiredService<SubscriptionRunner>().RunAsync(subscription.Id, manual: true, next, ct);
                await services.GetRequiredService<OpenItemService>().ForDocumentAsync(run.DocumentId ?? throw new InvalidOperationException("The subscription made no invoice: " + run.Error), ct);
            }

            await QuoteAsync(customers[Hotel], items);
        }

        private async Task BankAccountAsync()
        {
            var companies = services.GetRequiredService<CompanyService>();
            if ((await companies.BankAccountsAsync(ct)).Count == 0)
            {
                await companies.SaveBankAccountAsync(
                    new BankAccountInput(null, "Gesch\u00e4ftskonto", "Hamburger Sparkasse", "DE24 2005 0550 1904 2288 13", "HASPDEHHXXX", null, IsDefault: true), revision: null, ct);
            }
        }

        /// <summary>A person of the company with an account (no password: nobody signs in as it), and its key.</summary>
        private async Task<long> PersonAsync(string name, string role)
        {
            var (accounts, people) = (services.GetRequiredService<IAccounts>(), services.GetRequiredService<PeopleService>());
#pragma warning disable CA1308 // an address is written in small letters
            var email = name.Replace(' ', '.').ToLowerInvariant() + "@nordkurs.example";
#pragma warning restore CA1308
            var person = (await accounts.FindByEmailAsync(email, ct))?.Id
                ?? (await accounts.CreateAsync(new AccountInput { Name = name, Email = email, Role = AccountRole.User }, ct)).PersonId;
            if (await people.GetAsync(person, ct) is null)
            {
                var chosen = (await services.GetRequiredService<RoleService>().ListAsync(ct)).First(r => r.Key == role);
                await people.AddByEmailAsync(email, [chosen.Id], ct);
            }

            return person;
        }

        private async Task<Dictionary<string, Guid>> CustomersAsync()
        {
            var contacts = services.GetRequiredService<ContactService>();
            var result = new Dictionary<string, Guid>(StringComparer.Ordinal);
            foreach (var input in new ContactInput[]
                     {
                         new() { Name = Hotel, Street = "Hafenstra\u00dfe 21", PostalCode = "20359", City = "Hamburg", Email = "einkauf@hafenblick.example", Group = "rahmenvertrag", Source = "empfehlung" },
                         new() { Name = Studio, Street = "Bahrenfelder Stra\u00dfe 88", PostalCode = "22765", City = "Hamburg", Email = "hallo@studio-nordlicht.example", Group = "retainer", Source = "netzwerk" },
                         new() { Name = Practice, Street = "Waitzstra\u00dfe 9", PostalCode = "22607", City = "Hamburg", Email = "praxis@dr-albers.example", Group = "einzelauftrag", Source = "website" },

                         // a business in another country of the EU gets services here, never goods
                         new()
                         {
                             Name = Abroad, Street = "Donaul\u00e4nde 14", PostalCode = "4020", City = "Linz", Country = "AT", Email = "office@donaublick.example", VatId = "ATU87654321",
                             Group = "einzelauftrag", Source = "ausschreibung", TaxCase = TaxCaseKeys.EuService,
                         },
                     })
            {
                // the list, not the picker: somebody may have locked the contact meanwhile
                var name = input.Name!;
                result[name] = (await contacts.ListAsync(new ContactQuery(Search: name), ct)).Items.FirstOrDefault(c => c.Name == name)?.Id ?? (await contacts.CreateAsync(input with { IsCustomer = true }, ct)).Id;
            }

            return result;
        }

        private async Task<Dictionary<string, Guid>> ItemsAsync()
        {
            var items = services.GetRequiredService<ItemService>();
            var result = new Dictionary<string, Guid>(StringComparer.Ordinal);
            foreach (var (name, unit, price) in new[] { (Consulting, "stunde", 120m), (Workshop, "tag", 960m), (Care, "monat", 450m), (Travel, "km", 0.42m) })
            {
                result[name] = (await items.ListAsync(new ItemQuery(Search: name), ct)).Items.FirstOrDefault(i => i.Name == name)?.Id
                    ?? (await items.CreateAsync(new ItemInput { Kind = ItemKind.Service, Name = name, Unit = unit, SalesPrice = price }, ct)).Id;
            }

            return result;
        }

        /// <summary>
        /// The care of a studio, a contract over a year: its first month was invoiced by hand and paid, the subscription goes on from that invoice. A series
        /// never makes up for dates before it was started, so the demo cannot have more runs behind it than the one of today.
        /// </summary>
        /// <returns>The new subscription; null when there was one.</returns>
        private async Task<SubscriptionDto?> SubscriptionAsync(Guid customer, Guid care)
        {
            var subscriptions = services.GetRequiredService<SubscriptionService>();
            if ((await subscriptions.ListAsync(ListRequest.Default, ct)).Total > 0)
            {
                return null;
            }

            // a month with the same day, so the next date is today (the 31st has none in every month)
            var start = today.AddMonths(-1).Day == today.Day ? today.AddMonths(-1) : today.AddMonths(-2);
            var first = await IssueAsync(await InvoiceAsync(customer, start, "Betreuung monatlich", [(care, 1m)]));
            await PaidAsync(first, start.AddDays(8));
            var input = await subscriptions.PrepareFromInvoiceAsync(first.Id, new FromInvoiceInput(), ct);
            return await subscriptions.SaveAsync(input with { Name = "Betreuung monatlich", MinimumTermMonths = 12, RenewalMonths = 12, NoticeDays = 30, Start = true }, null, ct);
        }

        private async Task ProjectsAsync(Dictionary<string, Guid> customers, Guid consulting, long mara, long jonas)
        {
            if ((await _projects.ListAsync(ListRequest.Default, ct)).Total > 0)
            {
                return;
            }

            var software = await _projects.SaveAsync(
                new ProjectInput
                {
                    Name = "Einf\u00fchrung Warenwirtschaft", ContactId = customers[Hotel], ManagerId = mara, StartDate = today.AddDays(-28), EndDate = today.AddDays(45), BudgetHours = 80m,
                    BudgetAmount = 9600m, HourlyRate = 120m, ItemId = consulting,
                },
                ct: ct);
            var planned = await _projects.AddMilestoneAsync(software.Id, new MilestoneInput("Anforderungen gekl\u00e4rt", today.AddDays(-14)), ct);
            await _projects.AddMilestoneAsync(software.Id, new MilestoneInput("Testbetrieb", today.AddDays(12)), ct);
            await _projects.AddMilestoneAsync(software.Id, new MilestoneInput("Start mit allen Bereichen", today.AddDays(40)), ct);
            await _projects.ToggleMilestoneAsync(software.Id, planned.Milestones[0].Id, ct);
            var website = await _projects.SaveAsync(
                new ProjectInput
                {
                    Name = "Neuer Webauftritt", ContactId = customers[Studio], ManagerId = jonas, StartDate = today.AddDays(-20), EndDate = today.AddDays(6), BudgetHours = 20m, HourlyRate = 110m,
                    ItemId = consulting,
                },
                ct: ct);

            var times = services.GetRequiredService<TimeService>();
            async Task Book(ProjectDto project, long person, int daysAgo, decimal hours, string text, bool billable = true) =>
                await times.BookAsync(new TimeInput { ProjectId = project.Id, PersonId = person, WorkDate = Workday(daysAgo), Hours = hours, Description = text, Billable = billable }, ct);

            await Book(software, mara, 27, 6m, "Auftakt und Bestandsaufnahme");
            await Book(software, jonas, 25, 7.5m, "Abl\u00e4ufe aufgenommen");
            await Book(software, mara, 20, 5m, "Anforderungen abgestimmt");
            await Book(software, jonas, 16, 8m, "Vergleich der Anbieter");
            await Book(software, mara, 6, 4.5m, "Workshop mit der K\u00fcche");
            await Book(software, jonas, 5, 7m, "Stammdaten vorbereitet");
            await Book(software, jonas, 2, 6.5m, "Testsystem eingerichtet");
            await Book(software, mara, 1, 1m, "Angebot f\u00fcr die Schulung", billable: false);
            await Book(website, jonas, 18, 7m, "Konzept und Aufbau");
            await Book(website, mara, 13, 4m, "Texte abgestimmt");
            await Book(website, jonas, 11, 6.5m, "Seiten umgesetzt");
            await Book(website, jonas, 4, 4m, "Korrekturen");

            // the first two weeks are on an invoice
            var bill = await services.GetRequiredService<ProjectBillingService>().BillAsync(software.Id, new BillingInput(To: today.AddDays(-14)), ct);
            var draft = await _documents.GetAsync(bill.Run.DocumentId, ct) ?? throw new InvalidOperationException("The invoice of the project is gone.");
            await IssueAsync(await _documents.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { DocumentDate = today.AddDays(-7) }, draft.Revision, ct));
        }

        /// <summary>A quote that waits for its answer.</summary>
        private async Task QuoteAsync(Guid customer, Dictionary<string, Guid> items)
        {
            if ((await _documents.SummaryAsync(new DocumentQuery(SalesDocuments.Quote), ct)).Count > 0)
            {
                return;
            }

            var defaults = services.GetRequiredService<SalesDefaults>().For(SalesDocuments.Quote);
            var quote = await WriteAsync(SalesDocuments.Quote, defaults, customer, today.AddDays(-3), "Schulung der Teams", [(items[Workshop], 3m), (items[Consulting], 6m)]);
            await _documents.TransitionAsync(quote.Id, QuoteActions.Send, quote.Revision, ct: ct);
        }

        private Task<DocumentDto> InvoiceAsync(Guid customer, DateOnly date, string subject, (Guid Item, decimal Quantity)[] lines) =>
            WriteAsync(InvoicingDocuments.Invoice, services.GetRequiredService<InvoicingDefaults>().Invoice, customer, date, subject, lines);

        private async Task<DocumentDto> WriteAsync(string type, DocumentDefaults defaults, Guid customer, DateOnly date, string subject, (Guid Item, decimal Quantity)[] lines)
        {
            var input = await _editor.NewAsync(type, defaults, ct) with { DocumentDate = date, Subject = subject };
            if (type == InvoicingDocuments.Invoice)
            {
                input = input with { SupplyDate = date };
            }
            else if (input.ValidUntil is not null)
            {
                input = input with { ValidUntil = date.AddDays(30) };
            }

            input = await _editor.ApplyContactAsync(type, input, customer, ct: ct);
            var written = new List<DocumentLineInput>();
            foreach (var (item, quantity) in lines)
            {
                written.Add(await _editor.ResolveLineAsync(type, input, item, quantity, ct: ct));
            }

            return await _documents.CreateAsync(type, input with { Lines = written }, ct);
        }

        /// <summary>Issues an invoice and opens its item at once: the events of it are delivered by the app, which may not run yet.</summary>
        private async Task<DocumentDto> IssueAsync(DocumentDto draft)
        {
            var issued = await _documents.TransitionAsync(draft.Id, InvoiceActions.Issue, draft.Revision, ct: ct);
            await services.GetRequiredService<OpenItemService>().ForDocumentAsync(issued.Id, ct);
            return issued;
        }

        private async Task PaidAsync(DocumentDto invoice, DateOnly day)
        {
            if (await services.GetRequiredService<OpenItemService>().ForDocumentAsync(invoice.Id, ct) is { } open)
            {
                await services.GetRequiredService<PaymentService>().RecordAsync(
                    new PaymentInput
                    {
                        Date = day,
                        Amount = open.Item.Open,
                        Method = "transfer",
                        Reference = open.Item.DocumentNumber,
                        Allocations = [new AllocationInput(open.Item.Id, open.Item.Open)],
                    },
                    ct);
            }
        }

        /// <summary>The day so many days ago, the Friday before it for a weekend.</summary>
        private DateOnly Workday(int daysAgo)
        {
            var day = today.AddDays(-daysAgo);
            return day.DayOfWeek switch { DayOfWeek.Saturday => day.AddDays(-1), DayOfWeek.Sunday => day.AddDays(-2), _ => day };
        }
    }
}
