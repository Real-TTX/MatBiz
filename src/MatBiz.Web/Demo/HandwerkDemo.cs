using System.Text.Json;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Projects;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Site;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Companies;
using MatBiz.Domain.Site;
using MatBiz.Domain.Tax;
using MatBiz.Items.Business;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Rights;
using MatBiz.Payments.Business;
using MatBiz.Projects.Business;
using MatBiz.Sales.Business;
using MatBiz.Site.Business;
using MatBiz.Staff.Business;

namespace MatBiz.Web.Demo;

/// <summary>
/// The sample company of the industry "Handwerk" (B-03): „Elektro Brandt GmbH" in Hamburg, made with the industry like any new company and filled through the
/// public services of the modules: customers and a subcontractor, services and material, six open building sites from planned to accepted and a finished one of a
/// private customer, their sheets and invoices (two builders under reverse charge), four persons with the hours of this week, and an open quote.
/// </summary>
/// <remarks>
/// As <see cref="DienstleistungDemo"/>: it runs after every seeder of Klangwerk, works in a scope of its own, leaves the ids of Klangwerk alone, and writes each
/// kind of record only when the company has none of it. Every date follows today.
/// </remarks>
public sealed class HandwerkDemo(CompanyService companies, CompanyCreationService creation, IServiceScopeFactory scopes) : IDemoData
{
    /// <summary>The industry.</summary>
    public const string Edition = "handwerk";

    /// <summary>The key the company is remembered under.</summary>
    public const string CompanyKey = "company.brandt";

    /// <summary>The name of the company.</summary>
    public const string CompanyName = "Elektro Brandt GmbH";

    /// <summary>A builder: the day care centre, under reverse charge.</summary>
    public const string Builder = "Hansebau GmbH";

    /// <summary>The other builder: the flats, under reverse charge.</summary>
    public const string SecondBuilder = "Nordprojekt Bau GmbH";

    /// <summary>The hotel with the second progress invoice as a draft.</summary>
    public const string Hotel = "Hotel Hafenblick KG";

    /// <summary>The practice whose site is accepted and waits for the final invoice; its progress invoice is overdue.</summary>
    public const string Practice = "Praxis Dr. Albers";

    /// <summary>The customer with the wallboxes, and with the open quote.</summary>
    public const string Studio = "Studio Nordlicht";

    /// <summary>The customer whose site starts in some weeks.</summary>
    public const string Cafe = "Caf\u00e9 Elbblick";

    /// <summary>The private customer: the invoice says the share of labour.</summary>
    public const string Private = "Anke Sommer";

    /// <summary>The subcontractor with a certificate until the end of the year.</summary>
    public const string Subcontractor = "Trockenbau Wulf";

    private const string Fitter = "Monteurstunde";
    private const string Master = "Meisterstunde";
    private const string Cable = "Leitung NYM-J 3\u00d71,5";
    private const string Socket = "Steckdose mit Montage";
    private const string Board = "Unterverteilung";
    private const string Wallbox = "Wallbox 11 kW";
    private const string Travel = "Anfahrt";

    public int Order => 960;

    public string Key => "editions.handwerk";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var company = await CompanyAsync(context, ct);
        await using (var before = scopes.CreateAsyncScope())
        using (before.ServiceProvider.GetRequiredService<IBizHost>().RunAs(BizActor.System(company)))
        {
            // the industry only recommends the staff; a scope of its own, so that what comes after it knows the module
            await before.ServiceProvider.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Staff, withRequirements: true, ct);
        }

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
                Street = "Gewerbering 18",
                PostalCode = "22113",
                City = "Hamburg",
                Country = "DE",
                Email = "buero@elektro-brandt.example",
                Website = "https://elektro-brandt.example",
                Phone = "+49 40 5550 218",
                Manager = "Gesch\u00e4ftsf\u00fchrung: Katrin Brandt",
                TaxNumber = "27/456/12345",
                VatId = "DE318204467",
                Register = "Amtsgericht Hamburg, HRB 171833",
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
        private readonly SiteService _sites = services.GetRequiredService<SiteService>();
        private readonly MeasurementService _sheets = services.GetRequiredService<MeasurementService>();
        private readonly SiteBillingService _billing = services.GetRequiredService<SiteBillingService>();

        public async Task RunAsync()
        {
            await BankAccountAsync();
            var team = new Team(
                await PersonAsync("Jonas Petersen", RoleRules.Manager),
                await PersonAsync("Mehmet Arslan", RoleRules.Staff),
                await PersonAsync("Lea Hoffmann", RoleRules.Staff),
                await PersonAsync("Tim Schr\u00f6der", RoleRules.Staff));
            await EmployeesAsync(team);
            var contacts = await ContactsAsync();
            var items = await ItemsAsync();
            if ((await _sites.ListAsync(ListRequest.Default, ct)).Total == 0)
            {
                await SitesAsync(contacts, items, team);
            }

            await HoursAsync(contacts, items, team);
            await QuoteAsync(contacts[Studio], items);
        }

        private async Task BankAccountAsync()
        {
            var companies = services.GetRequiredService<CompanyService>();
            if ((await companies.BankAccountsAsync(ct)).Count == 0)
            {
                await companies.SaveBankAccountAsync(
                    new BankAccountInput(null, "Gesch\u00e4ftskonto", "Hamburger Sparkasse", "DE23 2005 0550 1203 4471 90", "HASPDEHHXXX", null, IsDefault: true), revision: null, ct);
            }
        }

        // --------------------------------------------------------------------------------------------------------- people

        /// <summary>A person of the company with an account (no password: nobody signs in as it), and its key.</summary>
        private async Task<long> PersonAsync(string name, string role)
        {
            var (accounts, people) = (services.GetRequiredService<IAccounts>(), services.GetRequiredService<PeopleService>());
            var email = Address(name);
            var person = (await accounts.FindByEmailAsync(email, ct))?.Id
                ?? (await accounts.CreateAsync(new AccountInput { Name = name, Email = email, Role = AccountRole.User }, ct)).PersonId;
            if (await people.GetAsync(person, ct) is null)
            {
                var chosen = (await services.GetRequiredService<RoleService>().ListAsync(ct)).First(r => r.Key == role);
                await people.AddByEmailAsync(email, [chosen.Id], ct);
            }

            return person;
        }

#pragma warning disable CA1308 // an address is written in small letters
        private static string Address(string name) => name.Replace(' ', '.').Replace("\u00f6", "oe", StringComparison.Ordinal).ToLowerInvariant() + "@elektro-brandt.example";
#pragma warning restore CA1308

        private async Task EmployeesAsync(Team team)
        {
            var employees = services.GetRequiredService<EmployeeService>();
            var known = (await employees.ListAsync(new EmployeeQuery(), ct)).Select(e => e.PersonId).ToHashSet();
            foreach (var (person, first, last, position, entry, vacation) in new[]
                     {
                         (team.Jonas, "Jonas", "Petersen", "Bauleitung", new DateOnly(2016, 4, 1), 30),
                         (team.Mehmet, "Mehmet", "Arslan", "Montage", new DateOnly(2018, 9, 1), 28),
                         (team.Lea, "Lea", "Hoffmann", "Montage", new DateOnly(2021, 2, 1), 28),
                         (team.Tim, "Tim", "Schr\u00f6der", "Ausbildung", new DateOnly(2025, 8, 1), 27),
                     })
            {
                if (!known.Contains(person))
                {
                    await employees.CreateAsync(
                        new EmployeeInput
                        {
                            FirstName = first, LastName = last, PersonId = person, Email = Address(first + " " + last), Position = position, Department = "Baustellen", EntryDate = entry,
                            WeeklyHours = 40m, VacationDays = vacation,
                        },
                        ct: ct);
                }
            }
        }

        // --------------------------------------------------------------------------------------------------------- contacts and items

        private async Task<Dictionary<string, Guid>> ContactsAsync()
        {
            var contacts = services.GetRequiredService<ContactService>();
            var result = new Dictionary<string, Guid>(StringComparer.Ordinal);
            foreach (var input in new ContactInput[]
                     {
                         // two builders: they owe the tax themselves, so their contacts say it
                         new()
                         {
                             Name = Builder, Street = "Kattrepelsbr\u00fccke 4", PostalCode = "20095", City = "Hamburg", Email = "rechnung@hansebau.example", VatId = "DE811204735", Group = "bauunternehmen",
                             Source = "ausschreibung", TaxCase = TaxCaseKeys.ReverseCharge,
                         },
                         new()
                         {
                             Name = SecondBuilder, Street = "Wendenstra\u00dfe 130", PostalCode = "20537", City = "Hamburg", Email = "buchhaltung@nordprojekt-bau.example", VatId = "DE814556203",
                             Group = "bauunternehmen", Source = "architekt", TaxCase = TaxCaseKeys.ReverseCharge,
                         },
                         new() { Name = Hotel, Street = "Hafenstra\u00dfe 21", PostalCode = "20359", City = "Hamburg", Email = "technik@hafenblick.example", Group = "gewerbe", Source = "empfehlung" },
                         new() { Name = Practice, Street = "Waitzstra\u00dfe 9", PostalCode = "22607", City = "Hamburg", Email = "praxis@dr-albers.example", Group = "gewerbe", Source = "architekt" },
                         new() { Name = Studio, Street = "Bahrenfelder Stra\u00dfe 88", PostalCode = "22765", City = "Hamburg", Email = "hallo@studio-nordlicht.example", Group = "gewerbe", Source = "website" },
                         new() { Name = Cafe, Street = "\u00d6velg\u00f6nne 12", PostalCode = "22605", City = "Hamburg", Email = "gastraum@cafe-elbblick.example", Group = "gewerbe", Source = "notdienst" },
                         new()
                         {
                             Kind = ContactKind.Person, FirstName = "Anke", LastName = "Sommer", Street = "Rosenweg 7", PostalCode = "22589", City = "Hamburg", Email = "anke.sommer@post.example", Group = "privat",
                             Source = "empfehlung",
                         },
                         new()
                         {
                             Name = Subcontractor, IsSupplier = true, Street = "Billh\u00f6rner Weg 40", PostalCode = "20539", City = "Hamburg", Email = "info@trockenbau-wulf.example", Group = "subunternehmer",
                             CustomFields = Values(("freistellung-bis", $"{today.Year}-12-31"), ("steuernummer-bau", "46/210/00317")),
                         },
                     })
            {
                // the list, not the picker: somebody may have locked the contact meanwhile
                var name = input.Name ?? input.FirstName + " " + input.LastName;
                result[name] = (await contacts.ListAsync(new ContactQuery(Search: name), ct)).Items.FirstOrDefault(c => c.Name == name)?.Id ?? (await contacts.CreateAsync(input with { IsCustomer = !input.IsSupplier }, ct)).Id;
            }

            return result;
        }

        private async Task<Dictionary<string, Guid>> ItemsAsync()
        {
            var items = services.GetRequiredService<ItemService>();
            var result = new Dictionary<string, Guid>(StringComparer.Ordinal);
            foreach (var (name, kind, unit, price) in new[]
                     {
                         (Fitter, ItemKind.Service, "stunde", 58m), (Master, ItemKind.Service, "stunde", 75m), (Travel, ItemKind.Service, "pauschale", 50m), (Socket, ItemKind.Service, "stueck", 46m),
                         (Cable, ItemKind.Goods, "m", 2.40m), (Board, ItemKind.Goods, "stueck", 1450m), (Wallbox, ItemKind.Goods, "stueck", 1180m),
                     })
            {
                // the material is bought for each site: nobody counts it
                result[name] = (await items.ListAsync(new ItemQuery(Search: name), ct)).Items.FirstOrDefault(i => i.Name == name)?.Id
                    ?? (await items.CreateAsync(new ItemInput { Kind = kind, Name = name, Unit = unit, SalesPrice = price, TracksStock = false }, ct)).Id;
            }

            return result;
        }

        // --------------------------------------------------------------------------------------------------------- the sites

        private async Task SitesAsync(Dictionary<string, Guid> contacts, Dictionary<string, Guid> items, Team team)
        {
            Task<SiteDto> Site(string customer, string name, string street, string city, int ordered, int start, string manager, string access, params (string Item, decimal Quantity)[] lines) =>
                SiteAsync(contacts[customer], name, (street, city), today.AddDays(-ordered), today.AddDays(-start), team.Jonas, manager, access, [.. lines.Select(l => (items[l.Item], l.Quantity))]);

            // in the order they came in; the lines of the sheets below follow the lines of the order
            var flats = await Site(
                SecondBuilder, "Wohnanlage Elbterrassen", "Elbterrassen 5", "22587 Hamburg", 82, 75, "Herr Voss, Nordprojekt", "Bauzaun Tor 2, Anmeldung im Container",
                (Board, 20m), (Cable, 2625m), (Fitter, 400m), (Master, 60m), (Travel, 20m));
            var wing = await Site(
                Hotel, "Sanierung Westfl\u00fcgel", "Hafenstra\u00dfe 21", "20359 Hamburg", 70, 60, "Haustechnik des Hotels", "Lieferanteneingang, Schl\u00fcssel an der Rezeption",
                (Fitter, 350m), (Socket, 200m), (Cable, 3750m), (Master, 40m), (Travel, 10m));
            var practice = await Site(
                Practice, "Praxisumbau", "Waitzstra\u00dfe 9", "22607 Hamburg", 66, 58, "Architekturb\u00fcro Behn", "Nur au\u00dferhalb der Sprechzeiten",
                (Board, 4m), (Master, 40m), (Cable, 2000m), (Fitter, 124m), (Socket, 148m), (Travel, 8m));
            var house = await Site(
                Private, "Wallbox Rosenweg", "Rosenweg 7", "22589 Hamburg", 44, 34, "Anke Sommer", "Vorher anrufen",
                (Wallbox, 1m), (Cable, 25m), (Fitter, 6m), (Master, 2m), (Travel, 1m));
            var nursery = await Site(
                Builder, "Neubau Kita Sonnenweg", "Sonnenweg 3", "22111 Hamburg", 36, 26, "Frau Kr\u00fcger, Hansebau", "Schl\u00fcsseltresor am Bauzaun",
                (Board, 10m), (Socket, 400m), (Cable, 5000m), (Fitter, 700m), (Master, 80m), (Travel, 10m));
            var garage = await Site(
                Studio, "Wallboxen Tiefgarage", "Bahrenfelder Stra\u00dfe 88", "22765 Hamburg", 20, 13, "Hausmeister Lorenz", "Einfahrt nur mit Karte, H\u00f6he 2,00 m",
                (Wallbox, 10m), (Board, 1m), (Travel, 6m), (Cable, 500m), (Fitter, 25m), (Master, 8m));
            await Site(
                Cafe, "Beleuchtung Gastraum", "\u00d6velg\u00f6nne 12", "22605 Hamburg", 8, -24, "Leitung des Caf\u00e9s", "Montags geschlossen",
                (Socket, 60m), (Fitter, 60m), (Cable, 650m), (Master, 22m), (Travel, 3m));

            foreach (var site in new[] { flats, wing, practice, house, nursery, garage })
            {
                await _sites.SetStatusAsync(site.Id, SiteStatus.Running, ct: ct);
            }

            // the invoices in the order of their dates, as their numbers count
            await SheetAsync(flats, "H\u00e4user A und B", 56, team.Mehmet, "Haus A und B", ["2 \u00d7 4", "2 \u00d7 525", "160", "24", "8"]);
            var paid = await IssueAsync(await BillAsync(flats, SiteInvoiceKind.Progress), 52);
            await PaidAsync(paid, today.AddDays(-40));

            await SheetAsync(practice, "Behandlungsr\u00e4ume", 36, team.Lea, "Erdgeschoss", ["3", "30", "3 \u00d7 500", "93", "3 \u00d7 37", "6"]);
            await IssueAsync(await BillAsync(practice, SiteInvoiceKind.Progress), 33);

            await SheetAsync(house, "Garage", 25, team.Mehmet, "Garage", ["1", "18 + 7", "6", "2", "1"]);
            await _sites.SetStatusAsync(house.Id, SiteStatus.Accepted, today.AddDays(-24), ct: ct);
            var final = await IssueAsync(await BillAsync(house, SiteInvoiceKind.Final), 21);
            await PaidAsync(final, today.AddDays(-10));

            await SheetAsync(wing, "1. Obergeschoss", 14, team.Mehmet, "Zimmer 101 bis 112", ["105", "12 \u00d7 5", "9 \u00d7 125", "12", "3"]);
            await IssueAsync(await BillAsync(wing, SiteInvoiceKind.Progress), 12);

            await SheetAsync(flats, "H\u00e4user C und D", 11, team.Mehmet, "Haus C und D", ["2 \u00d7 4", "2 \u00d7 525", "160", "24", "8"]);
            await IssueAsync(await BillAsync(flats, SiteInvoiceKind.Progress), 9);

            await SheetAsync(nursery, "Erdgeschoss", 6, team.Lea, "Gruppenr\u00e4ume 1 bis 4", ["2", "4 \u00d7 20", "4 \u00d7 250", "140", "16", "2"]);
            await IssueAsync(await BillAsync(nursery, SiteInvoiceKind.Progress), 4);

            // what is under way: a draft of the hotel, open sheets of the day care centre and the garage, and the practice accepted, its final invoice still to come
            await SheetAsync(wing, "2. Obergeschoss", 3, team.Mehmet, "Zimmer 201 bis 212", ["105", "12 \u00d7 5", "9 \u00d7 125", "12", "3"]);
            await BillAsync(wing, SiteInvoiceKind.Progress);
            await SheetAsync(practice, "Empfang und Keller", 5, team.Lea, "Empfang, Keller", ["1", "10", "4 \u00d7 125", "31", "37", "2"]);
            await _sites.SetStatusAsync(practice.Id, SiteStatus.Accepted, today.AddDays(-2), ct: ct);
            await SheetAsync(garage, "Stellpl\u00e4tze 1 bis 3", 4, team.Tim, "Ebene -1", ["3", null, "2", "3 \u00d7 40", "6", "2"]);
            await SheetAsync(nursery, "Obergeschoss", 1, team.Lea, "Gruppenr\u00e4ume 5 und 6", [null, "2 \u00d7 20", "2 \u00d7 250"], finished: false);

            // the events of the invoices are delivered by the app, which may not run yet: the sites learn of them here
            await _billing.CatchUpAsync(ct);
            await _sites.SetStatusAsync(house.Id, SiteStatus.Closed, ct: ct);
        }

        /// <summary>A confirmed order and the site made from it, with the fields of the industry.</summary>
        private async Task<SiteDto> SiteAsync(
            Guid customer, string name, (string Street, string City) place, DateOnly ordered, DateOnly start, long manager, string onSite, string access, (Guid Item, decimal Quantity)[] lines)
        {
            var defaults = services.GetRequiredService<SalesDefaults>().For(SalesDocuments.Order);
            var order = await WriteAsync(SalesDocuments.Order, defaults, customer, ordered, name, lines);
            await _documents.TransitionAsync(order.Id, OrderActions.Confirm, order.Revision, ct: ct);
            return await _sites.SaveAsync(
                await _sites.FromOrderAsync(order.Id, ct) with
                {
                    Street = place.Street, PostalCode = place.City[..5], City = place.City[6..], ManagerId = manager, StartDate = start, ReverseCharge = order.TaxCase == TaxCaseKeys.ReverseCharge,
                    CustomFields = Values(("gewerk", "elektro"), ("bauleiter", onSite), ("zugang", access)),
                },
                ct: ct);
        }

        /// <summary>A sheet with one formula for each line of the site's order (null: nothing measured there).</summary>
        private async Task SheetAsync(SiteDto site, string title, int daysAgo, long person, string location, string?[] formulas, bool finished = true)
        {
            var sheet = await _sheets.SaveAsync(new MeasurementInput { SiteId = site.Id, Title = title, MeasureDate = today.AddDays(-daysAgo), PersonId = person }, ct: ct);
            var lines = (await _sites.ProgressAsync(site.Id, ct)).Orders.Single().Lines;
            foreach (var (line, formula) in lines.Zip(formulas))
            {
                if (formula is not null)
                {
                    await _sheets.AddLineAsync(sheet.Id, new MeasurementLineInput { OrderLineId = line.OrderLineId, Location = location, Formula = formula }, ct);
                }
            }

            if (finished)
            {
                await _sheets.FinalizeAsync(sheet.Id, ct: ct);
            }
        }

        private async Task<Guid> BillAsync(SiteDto site, SiteInvoiceKind kind) => (await _billing.DraftAsync(site.Id, new SiteBillingInput { Kind = kind }, ct)).Invoice.DocumentId;

        // --------------------------------------------------------------------------------------------------------- hours and the quote

        /// <summary>
        /// The hours of this week, as far as it is: hours can only be booked on a project (E-05), so there is one for each site. They are not billable, the site bills what was
        /// measured; the emergency service is billed by the hour.
        /// </summary>
        private async Task HoursAsync(Dictionary<string, Guid> contacts, Dictionary<string, Guid> items, Team team)
        {
            var projects = services.GetRequiredService<ProjectService>();
            if ((await projects.ListAsync(ListRequest.Default, ct)).Total > 0)
            {
                return;
            }

            Task<ProjectDto> Project(string name, string customer, decimal? budget, DateOnly start) => projects.SaveAsync(
                new ProjectInput { Name = name, ContactId = contacts[customer], ManagerId = team.Jonas, StartDate = start, BudgetHours = budget, HourlyRate = 58m, ItemId = items[Fitter] }, ct: ct);

            var nursery = await Project("Neubau Kita Sonnenweg", Builder, 780m, today.AddDays(-26));
            var wing = await Project("Sanierung Westfl\u00fcgel", Hotel, 390m, today.AddDays(-60));
            var garage = await Project("Wallboxen Tiefgarage", Studio, 33m, today.AddDays(-13));
            var service = await Project("Notdienst", Cafe, null, today.AddDays(-30));

            var times = services.GetRequiredService<TimeService>();
            Task Book(ProjectDto project, long person, DateOnly day, decimal hours, string text, bool billable = false) =>
                times.BookAsync(new TimeInput { ProjectId = project.Id, PersonId = person, WorkDate = day, Hours = hours, Description = text, Billable = billable }, ct);

            var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            for (var day = monday; day <= today && day < monday.AddDays(5); day = day.AddDays(1))
            {
                await Book(nursery, team.Lea, day, 8m, "Leitungen Obergeschoss");
                await Book(nursery, team.Tim, day, 7.5m, "Dosen gesetzt");
                await Book(wing, team.Mehmet, day, 8m, "Zimmer 2. Obergeschoss");
                await Book(day == monday ? garage : nursery, team.Jonas, day, 3m, "Bauleitung");
            }

            await Book(service, team.Mehmet, monday, 1.5m, "St\u00f6rung im Gastraum behoben", billable: true);
        }

        /// <summary>A quote that waits for its answer.</summary>
        private async Task QuoteAsync(Guid customer, Dictionary<string, Guid> items)
        {
            if ((await _documents.SummaryAsync(new DocumentQuery(SalesDocuments.Quote), ct)).Count > 0)
            {
                return;
            }

            var defaults = services.GetRequiredService<SalesDefaults>().For(SalesDocuments.Quote);
            var quote = await WriteAsync(
                SalesDocuments.Quote, defaults, customer, today.AddDays(-3), "Zwei weitere Ladepunkte", [(items[Wallbox], 2m), (items[Cable], 90m), (items[Fitter], 6m), (items[Master], 2m), (items[Travel], 1m)]);
            await _documents.TransitionAsync(quote.Id, QuoteActions.Send, quote.Revision, ct: ct);
        }

        // --------------------------------------------------------------------------------------------------------- documents

        private async Task<DocumentDto> WriteAsync(string type, DocumentDefaults defaults, Guid customer, DateOnly date, string subject, (Guid Item, decimal Quantity)[] lines)
        {
            var input = await _editor.NewAsync(type, defaults, ct) with { DocumentDate = date, Subject = subject };
            if (input.ValidUntil is not null)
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

        /// <summary>Issues the draft of a site with the date so many days ago and opens its item at once: the events of it are delivered by the app.</summary>
        private async Task<DocumentDto> IssueAsync(Guid draft, int daysAgo)
        {
            var document = await _documents.GetAsync(draft, ct) ?? throw new InvalidOperationException("The draft of the site is gone.");
            document = await _documents.UpdateAsync(draft, DocumentInputs.From(document) with { DocumentDate = today.AddDays(-daysAgo) }, document.Revision, ct);
            var issued = await _documents.TransitionAsync(draft, InvoiceActions.Issue, document.Revision, ct: ct);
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

        private static JsonElement Values(params (string Key, string Value)[] values) => JsonSerializer.SerializeToElement(values.ToDictionary(v => v.Key, v => v.Value));
    }

    /// <summary>The four persons of the company.</summary>
    private sealed record Team(long Jonas, long Mehmet, long Lea, long Tim);
}
