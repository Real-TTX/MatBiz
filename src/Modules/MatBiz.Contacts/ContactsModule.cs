using MatBiz.Contacts.Business;
using MatBiz.Contacts.Data;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Contacts;

/// <summary>
/// The core module contacts (id <c>contacts</c>, V-01): companies and persons as one master, each a customer, a supplier, both or neither,
/// with further addresses, contact persons and a history. Other modules read contacts only through <see cref="IContactReader"/>.
/// </summary>
public sealed class ContactsModule : BizModule
{
    /// <summary>Reading contacts, their persons, addresses and history (every default role).</summary>
    public const string Read = "contacts.read";

    /// <summary>Creating and changing contacts, linking persons, writing the history.</summary>
    public const string Write = "contacts.write";

    /// <summary>Deleting (or locking) contacts.</summary>
    public const string Delete = "contacts.delete";

    /// <summary>Exporting the list of contacts.</summary>
    public const string Export = "contacts.export";

    /// <summary>The kind of record of a contact (custom fields, search, change log, attachments).</summary>
    public const string ContactType = "contacts.contact";

    /// <summary>The number range of contacts.</summary>
    public const string NumberRange = "contacts.contact";

    /// <summary>The country of a new contact and of an address without one.</summary>
    public const string DefaultCountry = "contacts.defaultCountry";

    /// <summary>Whether a contact needs an e-mail address.</summary>
    public const string RequireEmail = "contacts.requireEmail";

    /// <summary>The value list of salutations.</summary>
    public const string SalutationList = "contacts.salutation";

    /// <summary>The value list of industries.</summary>
    public const string IndustryList = "contacts.industry";

    /// <summary>The value list of groups of customers.</summary>
    public const string GroupList = "contacts.group";

    /// <summary>The value list of where a contact came from.</summary>
    public const string SourceList = "contacts.source";

    /// <summary>A contact was created (payload <see cref="ContactEvent"/>).</summary>
    public const string CreatedEvent = "contacts.contact.created";

    /// <summary>A contact, one of its addresses or contact persons changed, or it was locked.</summary>
    public const string UpdatedEvent = "contacts.contact.updated";

    /// <summary>A contact was deleted.</summary>
    public const string DeletedEvent = "contacts.contact.deleted";

    /// <summary>An entry was written to the history of a contact (payload <see cref="ContactNoteEvent"/>).</summary>
    public const string NoteAddedEvent = "contacts.note.added";

    public override string Id => ModuleIds.Contacts;

    public override string Icon => "users";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 10;

    public override void Describe(ModuleBuilder module) => module
        .Database<ContactsDbContext>()
        .Right(Read, "contacts.Right.Read", RightLevel.Viewer)
        .Right(Write, "contacts.Right.Write", RightLevel.Staff)
        .Right(Delete, "contacts.Right.Delete", RightLevel.Manager)
        .Right(Export, "contacts.Right.Export", RightLevel.Staff)
        .Menu(
            new MenuEntry("contacts.Menu.Customers", "/contacts?role=customer", "users", Read, Order: 10),
            new MenuEntry("contacts.Menu.Suppliers", "/contacts?role=supplier", "store", Read, Order: 20) { BesideModule = ModuleIds.Purchasing })
        .Create("contacts.New", "/contacts/Edit", "user", Write, order: 10)
        .Provides<IContactReader, ContactReader>()
        .Setting(new SettingDefinition(DefaultCountry, "contacts.Setting.DefaultCountry", SettingType.Text)
        {
            // no default: empty takes the country of the company (X-04), which the setting cannot know
            Pattern = "^[A-Z]{2}$", HintKey = "contacts.Setting.DefaultCountry.Hint",
        })
        .Setting(new SettingDefinition(RequireEmail, "contacts.Setting.RequireEmail", SettingType.Bool) { Default = "false" })
        .NumberRange(NumberRange, "contacts.Range.Contact", "K-{NNNNN}")
        .Event<ContactEvent>(CreatedEvent, 1, "contacts.Event.Created")
        .Event<ContactEvent>(UpdatedEvent, 1, "contacts.Event.Updated")
        .Event<ContactEvent>(DeletedEvent, 1, "contacts.Event.Deleted")
        .Event<ContactNoteEvent>(NoteAddedEvent, 1, "contacts.Event.NoteAdded")
        .CustomFields(ContactType, "contacts.Fields.Contact")
        .RecordType(ContactType, "contacts.Record.Contact", "users", "/contacts/Details?id={id}", Read)
        .RecordSource<ContactSource>()
        .Lookup(
            SalutationList,
            "contacts.Lookup.Salutation",
            new LookupSeed("herr", "contacts.Salutation.Mr"),
            new LookupSeed("frau", "contacts.Salutation.Ms"),
            new LookupSeed("divers", "contacts.Salutation.Diverse"))
        .Lookup(
            IndustryList,
            "contacts.Lookup.Industry",
            new LookupSeed("handel", "contacts.Industry.Trade"),
            new LookupSeed("handwerk", "contacts.Industry.Crafts"),
            new LookupSeed("industrie", "contacts.Industry.Manufacturing"),
            new LookupSeed("it", "contacts.Industry.It"),
            new LookupSeed("logistik", "contacts.Industry.Logistics"),
            new LookupSeed("gastronomie", "contacts.Industry.Hospitality"),
            new LookupSeed("gesundheit", "contacts.Industry.Health"),
            new LookupSeed("oeffentlich", "contacts.Industry.Public"),
            new LookupSeed("dienstleistung", "contacts.Industry.Services"))
        .Lookup(
            GroupList,
            "contacts.Lookup.Group",
            new LookupSeed("a", "contacts.Group.A"),
            new LookupSeed("b", "contacts.Group.B"),
            new LookupSeed("c", "contacts.Group.C"),
            new LookupSeed("haendler", "contacts.Group.Dealer"),
            new LookupSeed("endkunde", "contacts.Group.EndCustomer"),
            new LookupSeed("gastronomie", "contacts.Group.Gastronomy"))
        .Lookup(
            SourceList,
            "contacts.Lookup.Source",
            new LookupSeed("empfehlung", "contacts.Source.Referral"),
            new LookupSeed("messe", "contacts.Source.Fair"),
            new LookupSeed("website", "contacts.Source.Website"),
            new LookupSeed("kaltakquise", "contacts.Source.ColdCall"),
            new LookupSeed("bestand", "contacts.Source.Existing"));

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new ContactService(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<ContactsDbContext>(),
            sp.GetRequiredService<INumbers>(),
            sp.GetRequiredService<ICustomFields>(),
            sp.GetRequiredService<ILookups>(),
            sp.GetRequiredService<IModuleSettings<ContactsModule>>(),
            sp.GetServices<IContactUsage>(),
            sp.GetRequiredService<ITaxProfiles>(),
            sp.GetRequiredService<ICompanyReader>(),
            sp.GetRequiredService<ICompanyClock>(),
            sp.GetRequiredService<IRetention>));
        services.AddScoped(sp => new AddressService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ContactsDbContext>(), sp.GetRequiredService<IModuleSettings<ContactsModule>>(), sp.GetRequiredService<ICompanyReader>()));
        services.AddScoped(sp => new ContactLinkService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ContactsDbContext>()));
        services.AddScoped(sp => new ContactNoteService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ContactsDbContext>(), sp.GetRequiredService<IAccounts>()));
        services.AddList(ContactService.ListId, "/contacts", (sp, ct) => sp.GetRequiredService<ContactService>().ListDefinitionAsync(ct));
        services.AddNumberUsage<ContactNumbers>();
        services.AddChangeRecords<ContactRecords>();
        services.AddAttachmentAccess<ContactAttachments>();
        services.AddDemoData<ContactsDemo>();
    }
}
