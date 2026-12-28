using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Changes;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel;

/// <summary>The services of the kernel. The host registers its <see cref="Hosting.IBizHost"/> (scoped) itself.</summary>
public static class KernelServices
{
    /// <summary>
    /// Registers the core services of MatBiz: the kernel's database and the migrator, the change log, the audit log (the sink of
    /// every save, <see cref="IAuditLog"/> and <see cref="AuditTrail"/>), the companies (K-02), files and attachments (K-15), the number ranges (K-08), the settings (K-09), events and webhooks (K-07), the mail service (K-20), the default layout of the database
    /// (<see cref="BizDataOptions"/>; a host that wants a prefix registers its own) and the register of the modules (K-05) with every module
    /// found next to the application (<see cref="ModuleDiscovery"/>; the development modules only with <c>Modules:Sample</c>).
    /// </summary>
    public static IServiceCollection AddMatBizKernel(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<Demo.DemoSeeder>();

        services.TryAddSingleton(new BizDataOptions());
        services.TryAddScoped<IAuditSink, AuditLogSink>();
        services.TryAddScoped<IAuditLog, AuditLogWriter>();
        services.TryAddScoped<BizDbDependencies>();
        services.TryAddScoped<IChangeLog, ChangeLogReader>();
        services.AddBizDbContext<KernelDbContext>(BizContextType.KernelOrder);
        services.TryAddSingleton<AuditFields>();
        services.TryAddScoped(sp => new AuditTrail(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<AuditFields>()));
        Companies.CompanyServices.AddCompanies(services);
        Files.FileServices.AddFiles(services);
        Numbers.NumberServices.AddNumbers(services);
        Settings.SettingsServices.AddSettings(services);
        Events.EventServices.AddEvents(services);
        Fields.FieldServices.AddFields(services);
        Mail.MailServices.AddMail(services);
        Shell.ShellServices.AddShell(services);
        Lists.ListServices.AddLists(services);

        // K-13: links to records of every module, the search, actions and tabs on records of other modules, extensions of lines
        Records.RecordServices.AddRecords(services);

        // C-04: the page "Verbindungen" with the cards of every package, the last check of each connection
        Connections.ConnectionServices.AddConnections(services);

        // K-17: notifications from every event, "Zu erledigen" with its sources, the entry "Aufgaben"
        Notifications.NotificationServices.AddNotifications(services, configuration);
        Todos.TodoServices.AddTodos(services);

        // K-21: import and export over the targets and sources of the modules
        Transfer.TransferServices.AddTransfer(services, configuration);

        // K-18: "Heute" with the tiles of the modules, the layout per company and the section "home" of an industry
        Home.HomeServices.AddHome(services);

        // V-04: the document core (document types of the modules, drafts, issue, counter documents, chain), the tax profile, payment terms
        Documents.DocumentServices.AddDocuments(services);

        ModuleServices.AddModuleRegister(services);

        // V-02: the read contract of items while the module is off
        services.AddContractFallback<Contracts.Items.IItemReader, NullItemReader>();

        // V-09: what payments, tax and reports read of the invoices while the module invoicing is off
        services.AddContractFallback<Contracts.Invoicing.IInvoiceReader, NullInvoiceReader>();
        services.AddContractFallback<Contracts.Invoicing.IInvoiceDefaults, NullInvoiceDefaults>();

        // V-10: how money is booked and what is open while the module payments is off; what is locked while tax is (S-03)
        services.AddContractFallback<Contracts.Payments.IPaymentBooking, NullPaymentBooking>();
        services.AddContractFallback<Contracts.Payments.IReceivablesReader, NullReceivablesReader>();
        services.TryAddScoped<IInstallation, UnknownInstallation>();
        services.AddContractFallback<Contracts.Tax.IPeriodLocks, NullPeriodLocks>();
        services.AddContractFallback<Contracts.Tax.IRetention, NullRetention>();

        // S-02: the accounts the company assigned for DATEV while the module tax is off
        services.AddContractFallback<Contracts.Tax.IDatevAccounts, NullDatevAccounts>();

        // V-01: what other modules read of the contacts while the module contacts is off
        services.AddContractFallback<Contracts.Contacts.IContactReader, Contacts.NullContactReader>();

        // W-01: the stock other modules read and book at while the module stock is off
        services.AddContractFallback<Contracts.Stock.IStockReader, NullStockReader>();
        services.AddContractFallback<Contracts.Stock.IStockJournal, NullStockJournal>();
        services.AddContractFallback<Contracts.Tracking.ITrackingReader, NullTrackingReader>();
        services.AddContractFallback<Contracts.Stock.IStockBooking, NullStockBooking>();

        // W-03: what is on its way and where an item is bought while the module purchasing is off
        services.AddContractFallback<Contracts.Purchasing.IPurchaseReader, NullPurchaseReader>();

        // W-04: what suppliers billed and what is owed and paid to them while the module purchasing is off
        services.AddContractFallback<Contracts.Purchasing.IPurchaseInvoiceReader, NullPurchaseInvoiceReader>();
        services.AddContractFallback<Contracts.Purchasing.IPayablesReader, NullPayablesReader>();
        services.AddContractFallback<Contracts.Purchasing.IPayablesBooking, NullPayablesBooking>();

        // E-01: what is known of used goods and their margins while the module used is off
        services.AddContractFallback<Contracts.Used.IUsedItemReader, NullUsedItemReader>();
        services.AddContractFallback<Contracts.Used.IMarginReader, NullMarginReader>();

        // E-10: nobody signs the receipts of a till until a module brings a device (X-05)
        services.AddContractFallback<Contracts.Pos.IReceiptSigner, NullReceiptSigner>();

        // E-11: what the tills took in, for the bookkeeping
        services.AddContractFallback<Contracts.Pos.IShiftReader, NullShiftReader>();

        // C-06: no suggestions while the module assistant is off; the connection with a language model (the way to it comes with the host)
        services.AddContractFallback<Contracts.Assistant.ITextSuggester, NullTextSuggester>();
        Ai.AiServices.AddAi(services);
        Tasks.TaskServices.AddTasks(services);

        // C-07: issued invoices as copies in MatPaper, receipts marked there fetched into a list; what makes a draft of one while the module purchasing is off
        Archive.ArchiveServices.AddArchive(services);

        var development = bool.TryParse(configuration[ModuleDiscovery.DevelopmentSwitch], out var on) && on;

        // K-06: the industries, their terms over the texts, the order of the areas of the menu (replaces K-11's) and the page "Module"
        Editions.EditionServices.AddEditions(services, development);
        foreach (var module in ModuleDiscovery.Find(AppContext.BaseDirectory, development))
        {
            services.AddBizModule(module, configuration);
        }

        // K-04: the rights of the kernel, roles per company, the resolver behind BizActor.Rights, persons and keys
        Rights.RightServices.AddRights(services);

        // K-16: GET me, GET changes and the keys of Idempotency-Key of the client API
        Client.ClientServices.AddClient(services);

        // C-01: what MatBiz tells the Mat platform (catalogue, clean-up, the values of the events)
        Platform.PlatformServices.AddPlatform(services);
        services.TryAddSingleton(sp => new BizMigrator(
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetServices<BizContextType>(),
            sp.GetRequiredService<IModules>(),
            sp.GetRequiredService<ILogger<BizMigrator>>()));
        return services;
    }
}
