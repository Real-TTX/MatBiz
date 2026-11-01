using MatBiz.Sdk.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Channels.Data;

/// <summary>The sales channels MatBiz knows. Shopify and eBay are served through their APIs; the others through the browser extension "MatBiz".</summary>
public enum ChannelKind
{
    Shopify,
    Ebay,
    Kleinanzeigen,
    AudioMarkt,
    HifiForum,
}

public enum ListingStatus
{
    /// <summary>Prepared in MatBiz, not online yet.</summary>
    Draft,
    /// <summary>To be put online: by the background work (API channels) or by a person with the browser extension.</summary>
    Queued,
    Active,
    /// <summary>To be taken offline (sold elsewhere, article no longer for sale): by the background work or by a person.</summary>
    Ending,
    Ended,
    /// <summary>Sold on this channel.</summary>
    Sold,
    /// <summary>The channel refused it; <see cref="Listing.LastError"/> says why. Publishing again retries.</summary>
    Failed,
}

/// <summary>The offer of an article on one channel (one per article and channel; it is reused when the article is offered again).</summary>
public class Listing : TenantEntity
{
    public long ProductId { get; set; }

    public ChannelKind Channel { get; set; }

    public ListingStatus Status { get; set; } = ListingStatus.Draft;

    /// <summary>The title on the channel; empty: made from the article.</summary>
    public string? Title { get; set; }

    /// <summary>The final price on the channel (what the buyer pays); empty: from the article and the markup of the channel.</summary>
    public decimal? Price { get; set; }

    /// <summary>The id of the offer on the channel (Shopify product id, eBay offer/listing id, Kleinanzeigen ad id).</summary>
    public string? ExternalId { get; set; }

    public string? ExternalUrl { get; set; }

    /// <summary>The category on the channel (eBay category id, Kleinanzeigen category path); empty: the default of the channel.</summary>
    public string? ChannelCategory { get; set; }

    /// <summary>The picture ids that are on the channel (comma separated): pictures are uploaded again only when they changed.</summary>
    public string? SyncedImages { get; set; }

    /// <summary>The article changed while the offer is online: the channel needs the new text, price or pictures.</summary>
    public bool NeedsUpdate { get; set; }

    public string? LastError { get; set; }

    /// <summary>Why the offer is to end or ended ("verkauft über eBay", "Artikel inaktiv" …).</summary>
    public string? EndReason { get; set; }

    public DateTime? PublishedDate { get; set; }

    public DateTime? EndedDate { get; set; }

    public DateTime? SyncDate { get; set; }
}

public enum ChannelOrderStatus
{
    New,
    /// <summary>Handed to the sales module as an order (event <c>channels.order.received</c>).</summary>
    Transferred,
}

/// <summary>An order that came in through a channel (fetched from Shopify or eBay, or reported for a sale through Kleinanzeigen).</summary>
public class ChannelOrder : TenantEntity
{
    public ChannelKind Channel { get; set; }

    public string ExternalId { get; set; } = "";

    public DateTime OrderDate { get; set; }

    public ChannelOrderStatus Status { get; set; } = ChannelOrderStatus.New;

    public string BuyerName { get; set; } = "";

    public string? BuyerEmail { get; set; }

    public string? Street { get; set; }

    public string? PostalCode { get; set; }

    public string? City { get; set; }

    public string? Country { get; set; }

    /// <summary>What the buyer pays in total (items and shipping).</summary>
    public decimal Total { get; set; }

    public decimal Shipping { get; set; }

    public string Currency { get; set; } = "EUR";

    /// <summary>The lines (JSON: <see cref="ChannelOrderItem"/>).</summary>
    public string Items { get; set; } = "[]";
}

/// <summary>A line of an order from a channel: the article when MatBiz knows it, the quantity and the final price per piece.</summary>
public sealed record ChannelOrderItem(long? ProductId, string? ExternalItemId, string Title, decimal Quantity, decimal Price);

/// <summary>The articles as this module knows them: a read model written only by the events of the module "products".</summary>
public class ProductRef : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public long ProductId { get; set; }

    public string Number { get; set; } = "";

    public string Name { get; set; } = "";

    public string Status { get; set; } = "";

    public string Kind { get; set; } = "";

    public string? ShortDescription { get; set; }

    public string? Description { get; set; }

    public string? Manufacturer { get; set; }

    public string? ManufacturerNumber { get; set; }

    public string? Category { get; set; }

    public string? Gtin { get; set; }

    public decimal? SalesPrice { get; set; }

    public decimal VatRate { get; set; } = 19m;

    public bool MarginScheme { get; set; }

    public bool IsUnique { get; set; }

    /// <summary>A key of the value list <c>products.condition</c>.</summary>
    public string? Condition { get; set; }

    public string? SerialNumber { get; set; }

    public string? ConditionNote { get; set; }

    /// <summary>The struck-through former price (net, like the sales price).</summary>
    public decimal? CompareAtPrice { get; set; }

    /// <summary>The address part in a shop (<c>thorens-td-160</c>).</summary>
    public string? Handle { get; set; }

    public string? SeoTitle { get; set; }

    public string? SeoDescription { get; set; }

    /// <summary>The main article of a variant.</summary>
    public long? ParentId { get; set; }

    /// <summary>On a variant: its values (JSON <c>{"Farbe": "Silber"}</c>).</summary>
    public string? VariantValues { get; set; }

    /// <summary>On a main article: the attributes and their values (JSON <c>[{"name": "Farbe", "values": ["Schwarz", "Silber"]}]</c>).</summary>
    public string? VariantOptions { get; set; }

    /// <summary>The ids of the pictures, the main picture first.</summary>
    public List<long> Images { get; set; } = [];

    public bool IsDeleted { get; set; }

    public DateTime EventDate { get; set; }
}

/// <summary>When the background work last fetched the orders of a channel in a tenant.</summary>
public class ChannelSync : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public ChannelKind Channel { get; set; }

    public DateTime? OrdersFetchedDate { get; set; }

    public string? LastError { get; set; }
}

/// <summary>
/// An access a channel gave this tenant (the refresh token of eBay after "Mit eBay verbinden"), encrypted with the data protection of the host; never
/// in the audit log, never shown.
/// </summary>
public class ChannelCredential : AuditedEntity, ITenantOwned, INotAudited
{
    public long TenantId { get; set; }

    public ChannelKind Channel { get; set; }

    public string Protected { get; set; } = "";

    /// <summary>Until when the access holds (eBay: 18 months).</summary>
    public DateTime? ExpiresDate { get; set; }

    /// <summary>Sandbox or the real marketplace: an access holds only where it was given.</summary>
    public bool Sandbox { get; set; }
}

/// <summary>The database of the channel module: the schema <c>channels</c>, owned by this module alone.</summary>
public class ChannelsDbContext(DbContextOptions<ChannelsDbContext> options, ModuleDbDependencies deps) : ModuleDbContext(options, deps)
{
    public const string SchemaName = "channels";

    public override string Schema => SchemaName;

    protected override string Source => ChannelsModule.ModuleId;

    public DbSet<Listing> Listing => Set<Listing>();

    public DbSet<ChannelOrder> ChannelOrder => Set<ChannelOrder>();

    public DbSet<ProductRef> ProductRef => Set<ProductRef>();

    public DbSet<ChannelSync> ChannelSync => Set<ChannelSync>();

    public DbSet<ChannelCredential> ChannelCredential => Set<ChannelCredential>();

    protected override void OnModuleModelCreating(ModelBuilder b)
    {
        b.Entity<Listing>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId, x.Channel }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Price).HasColumnType("numeric(18,2)");
            e.Property(x => x.ExternalId).HasMaxLength(100);
            e.Property(x => x.ExternalUrl).HasMaxLength(500);
            e.Property(x => x.ChannelCategory).HasMaxLength(200);
            e.Property(x => x.SyncedImages).HasMaxLength(500);
            e.Property(x => x.LastError).HasMaxLength(1000);
            e.Property(x => x.EndReason).HasMaxLength(200);
        });
        b.Entity<ChannelOrder>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Channel, x.ExternalId }).IsUnique().HasFilter("\"UpdateState\" <> 0");
            e.Property(x => x.ExternalId).HasMaxLength(100);
            e.Property(x => x.BuyerName).HasMaxLength(200);
            e.Property(x => x.BuyerEmail).HasMaxLength(200);
            e.Property(x => x.Street).HasMaxLength(200);
            e.Property(x => x.PostalCode).HasMaxLength(20);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.Country).HasMaxLength(2);
            e.Property(x => x.Total).HasColumnType("numeric(18,2)");
            e.Property(x => x.Shipping).HasColumnType("numeric(18,2)");
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Items).HasColumnType("jsonb");
        });
        b.Entity<ProductRef>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ProductId }).IsUnique();
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.SalesPrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.VatRate).HasColumnType("numeric(5,2)");
            e.Property(x => x.CompareAtPrice).HasColumnType("numeric(18,4)");
            e.Property(x => x.VariantValues).HasColumnType("jsonb");
            e.Property(x => x.VariantOptions).HasColumnType("jsonb");
            e.HasIndex(x => new { x.TenantId, x.ParentId });
        });
        b.Entity<ChannelSync>().HasIndex(x => new { x.TenantId, x.Channel }).IsUnique();
        b.Entity<ChannelCredential>().HasIndex(x => new { x.TenantId, x.Channel, x.Sandbox }).IsUnique();
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> create the context without starting the application.</summary>
public sealed class ChannelsDesignFactory() : ModuleDesignTimeFactory<ChannelsDbContext>(ChannelsDbContext.SchemaName);
