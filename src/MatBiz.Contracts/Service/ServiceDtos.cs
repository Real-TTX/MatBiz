using System.Text.Json;
using System.Text.Json.Serialization;
using MatBiz.Domain.Service;

namespace MatBiz.Contracts.Service;

// The module "Service & Wartung" (id service, E-09): installations at the customer with the interval of their maintenance, and service orders with hours and material that
// become the draft of an invoice. A price that is null is not known yet: it is never taken for 0.

/// <summary>An installation at a customer that is looked after.</summary>
public sealed record AssetDto
{
    /// <summary>The id of the installation (its <c>AppId</c>).</summary>
    public required Guid Id { get; init; }

    /// <summary>The revision: give it back when changing or deleting.</summary>
    public long Revision { get; init; }

    /// <summary>The number (<c>A-00001</c>), given by the server.</summary>
    public required string Number { get; init; }

    public required string Name { get; init; }

    public string? SerialNumber { get; init; }

    /// <summary>The customer (a contact); null for none.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The name of the customer when the installation was saved last.</summary>
    public string? ContactName { get; init; }

    /// <summary>Where it stands.</summary>
    public string? Location { get; init; }

    public DateOnly? InstalledOn { get; init; }

    /// <summary>The months between two maintenances; null for none.</summary>
    public int? IntervalMonths { get; init; }

    public DateOnly? LastMaintenance { get; init; }

    /// <summary>The day of the next maintenance; null without an interval.</summary>
    public DateOnly? NextMaintenance { get; init; }

    /// <summary>Whether the next maintenance is due: it is reached, or will be within the days of the setting <c>service.dueDays</c>.</summary>
    public bool IsDue { get; init; }

    /// <summary>Whether the day of the next maintenance has passed.</summary>
    public bool IsOverdue { get; init; }

    /// <summary>Whether it is still looked after.</summary>
    public bool IsActive { get; init; }

    public string? Notes { get; init; }

    /// <summary>The maintenance that is open now; null for none. There is one at most.</summary>
    public Guid? OpenMaintenanceId { get; init; }

    /// <summary>The number of <see cref="OpenMaintenanceId"/>.</summary>
    public string? OpenMaintenanceNumber { get; init; }

    /// <summary>The custom fields; null in a list.</summary>
    public JsonElement? CustomFields { get; init; }

    public DateTime Created { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>What makes an installation.</summary>
public sealed record AssetInput
{
    /// <summary>The id the client chose for a new installation; null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }

    public string? Name { get; init; }

    public string? SerialNumber { get; init; }

    /// <summary>The customer, a contact of the module contacts.</summary>
    public Guid? ContactId { get; init; }

    public string? Location { get; init; }

    public DateOnly? InstalledOn { get; init; }

    /// <summary>The months between two maintenances, 1 to 120; null for none.</summary>
    public int? IntervalMonths { get; init; }

    public DateOnly? LastMaintenance { get; init; }

    /// <summary>The day of the next maintenance; left out, it is worked out of the last one, the day of the installation or today, and the interval.</summary>
    public DateOnly? NextMaintenance { get; init; }

    public bool IsActive { get; init; } = true;

    public string? Notes { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public JsonElement? CustomFields { get; init; }
}

/// <summary>A service order. A list has it without its items and texts.</summary>
public sealed record ServiceOrderDto
{
    /// <summary>The id of the order (its <c>AppId</c>).</summary>
    public required Guid Id { get; init; }

    /// <summary>The revision: give it back when changing or deleting.</summary>
    public long Revision { get; init; }

    /// <summary>The number (<c>S-00001</c>), given by the server.</summary>
    public required string Number { get; init; }

    public required string Title { get; init; }

    public ServiceOrderKind Kind { get; init; }

    public ServicePriority Priority { get; init; }

    public ServiceOrderStatus Status { get; init; }

    /// <summary>The states that can be chosen now (<see cref="ServiceStatusInput"/>).</summary>
    public IReadOnlyList<ServiceOrderStatus> NextStatuses { get; init; } = [];

    /// <summary>The customer (a contact); null for none.</summary>
    public Guid? ContactId { get; init; }

    /// <summary>The name of the customer when the order was saved last.</summary>
    public string? ContactName { get; init; }

    /// <summary>The installation it is about; null for none.</summary>
    public Guid? AssetId { get; init; }

    public string? AssetNumber { get; init; }

    public string? AssetName { get; init; }

    /// <summary>Who does it (<c>BizActor.PersonId</c>); null for nobody yet.</summary>
    public long? TechnicianId { get; init; }

    /// <summary>The name of who does it; null when it is no member of the company any more.</summary>
    public string? TechnicianName { get; init; }

    public DateOnly? ScheduledDate { get; init; }

    /// <summary>Whether it is open although its day has passed.</summary>
    public bool IsLate { get; init; }

    /// <summary>The day the work was done: the day of supply of its invoice.</summary>
    public DateOnly? DoneDate { get; init; }

    /// <summary>
    /// The day that is taken when the order is done and nobody names one: the last day with hours (without hours, of material that was not booked before the appointment), or the day it was
    /// done before it was taken up again when that is later, else today.
    /// Null once it is not open any more, and in a list.
    /// </summary>
    public DateOnly? SuggestedDoneDate { get; init; }

    /// <summary>What is to be done.</summary>
    public string? Description { get; init; }

    /// <summary>What was done.</summary>
    public string? Resolution { get; init; }

    /// <summary>The hours booked.</summary>
    public decimal Hours { get; init; }

    /// <summary>What the items come to without tax; null while the price of one is not known (<see cref="MissingPrices"/>).</summary>
    public decimal? Amount { get; init; }

    /// <summary>How many items have no price yet.</summary>
    public int MissingPrices { get; init; }

    /// <summary>The currency of the company.</summary>
    public required string Currency { get; init; }

    /// <summary>How many items there are.</summary>
    public int ItemCount { get; init; }

    /// <summary>The invoice, or its draft; null while it is not billed, and for who may not read invoices.</summary>
    public Guid? InvoiceId { get; init; }

    /// <summary>The number of the invoice once it is issued; null for who may not read invoices.</summary>
    public string? InvoiceNumber { get; init; }

    /// <summary>
    /// What the invoice (or its draft) comes to without tax: another amount than <see cref="Amount"/> when somebody changed the draft. Null without an invoice, for who may not read
    /// invoices, and in a list.
    /// </summary>
    public decimal? InvoiceAmount { get; init; }

    /// <summary>The currency of <see cref="InvoiceAmount"/>.</summary>
    public string? InvoiceCurrency { get; init; }

    /// <summary>Hours and material by their day; empty in a list.</summary>
    public IReadOnlyList<ServiceOrderItemDto> Items { get; init; } = [];

    /// <summary>The custom fields; null in a list.</summary>
    public JsonElement? CustomFields { get; init; }

    public DateTime Created { get; init; }

    public DateTime Updated { get; init; }
}

/// <summary>What makes a service order. Its state has a call of its own (<see cref="ServiceStatusInput"/>).</summary>
public sealed record ServiceOrderInput
{
    /// <summary>The id the client chose for a new order; null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision the client saw; null does not check.</summary>
    public long? Revision { get; init; }

    public string? Title { get; init; }

    public ServiceOrderKind Kind { get; init; }

    public ServicePriority Priority { get; init; } = ServicePriority.Normal;

    /// <summary>
    /// The customer, a contact of the module contacts; left out, it is the one the installation has now. An order that is done keeps the customer it has when it is left out. A
    /// maintenance that gets another installation gets the customer of that one with it, unless another one is named than it had.
    /// </summary>
    public Guid? ContactId { get; init; }

    /// <summary>The installation; a maintenance needs one.</summary>
    public Guid? AssetId { get; init; }

    /// <summary>Who does it: a member of the company.</summary>
    public long? TechnicianId { get; init; }

    /// <summary>The day it is planned for; a new order with one is scheduled.</summary>
    public DateOnly? ScheduledDate { get; init; }

    public string? Description { get; init; }

    /// <summary>What was done; it can be corrected until the order is billed.</summary>
    public string? Resolution { get; init; }

    /// <summary>The custom fields; left out, they stay as they are.</summary>
    public JsonElement? CustomFields { get; init; }
}

/// <summary>Hours or material of a service order.</summary>
public sealed record ServiceOrderItemDto
{
    public required Guid Id { get; init; }

    public long Revision { get; init; }

    public ServiceItemKind Kind { get; init; }

    public DateOnly WorkDate { get; init; }

    public string? Description { get; init; }

    /// <summary>The hours, or how much of the material.</summary>
    public decimal Quantity { get; init; }

    /// <summary>The unit the article had when it was booked; for hours null.</summary>
    public string? Unit { get; init; }

    /// <summary>The price of one without tax; null while nobody knows it, 0 for free of charge.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>What it comes to without tax; null without a price.</summary>
    public decimal? Amount { get; init; }

    /// <summary>The article of the module items; null for material that is only described.</summary>
    public Guid? ItemId { get; init; }

    /// <summary>Who worked; null for material.</summary>
    public long? PersonId { get; init; }

    /// <summary>The name of who worked.</summary>
    public string? PersonName { get; init; }
}

/// <summary>What makes an item of a service order.</summary>
public sealed record ServiceOrderItemInput
{
    /// <summary>The id the client chose for a new item: one the order has already is not booked again. Null lets the server choose.</summary>
    public Guid? Id { get; init; }

    /// <summary>The revision of the item the client saw; null does not check.</summary>
    public long? Revision { get; init; }

    public ServiceItemKind Kind { get; init; }

    /// <summary>The day; null for today.</summary>
    public DateOnly? WorkDate { get; init; }

    /// <summary>
    /// What was done or used; material with an article takes its name when left out. When a booking gets another article, the text it had counts as left out, and so does the price it had:
    /// both come from the new article.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>Hours in quarters, more than 0 and at most 24; of material at most two decimals.</summary>
    public decimal Quantity { get; init; }

    /// <summary>The price of one without tax, 0 for free of charge. Left out, it is the price of the article for this quantity, or of an hour from the settings. The price of the quantity before counts as left out when the quantity changes.</summary>
    public decimal? UnitPrice { get; init; }

    /// <summary>The article of material; used goods under the margin scheme are refused (<c>used_item</c>), they are sold with an invoice of their own.</summary>
    public Guid? ItemId { get; init; }

    /// <summary>Who worked; left out, the one who books, and later who it was before.</summary>
    public long? PersonId { get; init; }
}

/// <summary>Moves a service order to another state.</summary>
/// <param name="Status">One of <see cref="ServiceOrderDto.NextStatuses"/>.</param>
/// <param name="Resolution">What was done; needed for <see cref="ServiceOrderStatus.Done"/> unless the order has it already.</param>
/// <param name="Revision">The revision that was read; null does not check.</param>
/// <param name="DoneDate">The day the work was done, not after today; left out, <see cref="ServiceOrderDto.SuggestedDoneDate"/>. Only for <see cref="ServiceOrderStatus.Done"/>.</param>
public sealed record ServiceStatusInput(ServiceOrderStatus Status, string? Resolution = null, long? Revision = null, DateOnly? DoneDate = null);

/// <summary>A change that was made against <paramref name="Revision"/>.</summary>
/// <param name="Revision">The revision that was read; null does not check.</param>
public sealed record ServiceRevisionInput(long? Revision = null);

/// <summary>Bills a service order.</summary>
/// <param name="Revision">The revision that was read; null does not check.</param>
/// <param name="Again">
/// Bills it although another invoice (or draft) names the order as its reference already, a copy of one that was cancelled for instance. Without it that is refused:
/// <c>invoice_exists</c>.
/// </param>
public sealed record ServiceBillInput(long? Revision = null, bool Again = false);

/// <summary>The invoice a service order stands on.</summary>
/// <param name="Order">The order, billed.</param>
/// <param name="InvoiceId">The invoice, or its draft.</param>
/// <param name="Existing">Whether it was there already.</param>
public sealed record ServiceBillingDto(ServiceOrderDto Order, Guid InvoiceId, bool Existing);

/// <summary>What there is to do.</summary>
/// <param name="Open">Orders that are not done.</param>
/// <param name="Mine">Those of them the one who asks does.</param>
/// <param name="Late">Those of them whose day has passed.</param>
/// <param name="Unbilled">Orders that are done and on no invoice, without those that have nothing on them.</param>
/// <param name="Due">Installations whose maintenance is due and not planned yet.</param>
/// <param name="Overdue">Those of them whose day has passed.</param>
public sealed record ServiceSummaryDto(int Open, int Mine, int Late, int Unbilled, int Due, int Overdue);
